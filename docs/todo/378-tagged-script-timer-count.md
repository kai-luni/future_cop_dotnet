## Problem

An RPNS script can address a timer through command kind `0x7E`. The port correctly bypasses the entity queue but never writes the new repeat count. A disabled timer therefore stays disabled after a script rearms it.

## Evidence

- PS1 `b0b3084d`: `src/game/gameplay-ai/gInterpretEntityScript.c:379-385` (op 56, nonzero `c`) calls `gSendCommandByTag` (`func_8004DC64`, `src/game/gameplay-ai/gSendCommandByTag.c:46-61`). Kind `0x7E` calls `gSetScriptTimerCount` (`func_8004953C`, `src/game/boot-frontend/gSetScriptTimerCount.c:34-41`), not the ordinary tag walk.
- `tests/host/leaf_hw_free_b_harness.c:884-916`, `test_8004DC64`, `@leaf 8004DC64` forwards `(33,0x7E,44)` to a mock. `tests/host/leaf_final_harness.c:329-352`, `test_script_timer_count`, `@leaf 8004953C` checks the real signed count store and adjacent fields. `src/game/boot-frontend/gTickScriptTimers.c:44-59` skips zero and decrements only positive counts on success.
- Port `53e9b96e`: `src/FutureCop.Game/RpnsScriptVm.cs:464-468` forwards the three words. `src/FutureCop.View/LevelScene.cs:1256-1291` chains to `src/FutureCop.Game/PurchasePadSystem.cs:499-535`, where `0x7E` reaches neither a timer nor an entity. The live entries are read at `src/FutureCop.Game/PurchasePadSystem.cs:1766-1787`.
- `git grep -nE 'gSetScriptTimerCount|8004953C' -- tests` exits 1. In `tests/FutureCop.Assets.Tests/LinkedTurretTrackingTests.cs:1038-1048`, `0x7E` is the **tag**, not the kind; `tests/FutureCop.Assets.Tests/SchedulerCommandQueueTests.cs:276-280` uses it as a value.

## Task

Route exact kind `0x7E` to the live timer table in the tag hook. Preserve the full signed value, existing hook chaining, zero-tag self dispatch and other special kinds. Use valid timer indices; do not infer out-of-bounds PS1 behaviour.

## Acceptance

- Load timers through `LoadFromMission` with `PurchasePathTests.BuildSyntheticCfunMission`. Execute op 56 against its VM, not a replacement callback. Set entry 1 to `-123` and entry 2 to `2026`; only the addressed count changes. Kinds `0x7D`, `0x17E` and `0x69` leave timer counts alone. Test index zero at the setter boundary, not as a tagged VM send.
- With a true trigger and observable action, clear then rearm a nonzero index. Zero freezes remaining time; after expiry a positive count decrements once and a negative one persists. Check no entity command was queued. Also verify the scene wrapper with index 33 in `PA/CONFT.MIS` (57 timers) and value 44 before the next tick.
- Removing just the count write must fail the VM regression. Restore byte-for-byte, rebuild and rerun green. Report synthetic commands separately from any shipped script trigger.
