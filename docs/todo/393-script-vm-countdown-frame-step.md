## Problem

A positive RPNS countdown written by a script does not decay with gameplay time. A later script reading the same slot can keep seeing a nonzero value after retail has expired it. This is separate from the Cfun timer scheduler.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_a2_harness.c:541-551`, `t_misc`, `@leaf 80069D0C` (`gStepScriptVmCountdowns`). `src/game/boot-frontend/gStepScriptVmCountdowns.c:28-43` subtracts the amount from positive words in `D_8009F9A4[0..31]` only, then snaps results below 5 to zero.
- `src/game/gameplay-ai/gRunSoloSessionFrame.c:168-183` (`func_800271A4`) and `src/game/boot-frontend/gRunSessionFrame.c:216-231` (`func_80027510`) do this once with `gFrameDelta` before culling and command dispatch, inside the non-suspended block. `src/game/gameplay-ai/gInterpretEntityScript.c:225-238` reads the bank divided by 5 and stores values multiplied by 5.
- Port `53e9b96eb008485dc19e452cbb73029c1f5f2f16`: `src/FutureCop.Game/RpnsScriptVm.cs:246-254,409-441` initializes and operates on the bank. `git grep -n 'Countdowns' -- src tools/FcMainMenu` finds no frame decrement of that array. `src/FutureCop.View/LevelScene.cs:2154-2203` computes the effective delta and enters the entity passes; `:2237-2239` runs the separate Cfun timers. Their triggers use the shared VM at `src/FutureCop.Game/PurchasePadSystem.cs:1780-1782`.
- `git grep -nE '80069D0C|gStepScriptVmCountdowns' -- tests` returns only `tests/FutureCop.Assets.Tests/RpnsCountdownArithmeticTests.cs:10` (comment). Those tests exercise arithmetic; `PurchasePathTests.cs:990-1012` checks load-time zeroes and defaults, not a positive value crossing the threshold in a frame.

## Task

Give the existing VM state a reusable bank step mapped to `func_80069D0C`. Call it once in the common active frame with the simulation delta, not raw clock time, player count or locomotion steps. Do not move `RunScriptTimers` or change the opcode scale.

## Acceptance

- Transfer `t_misc` with delta 3: slots 0–4 starting at `[10,5,0,-3,8]` become `[7,0,0,-3,5]`; slot 31 goes from 100 to 97 and an extra guard word at 32 stays 50. Keep the guard in the leaf fixture, not the retail bank.
- Reuse the solo and two-player CONFT entry in `tests/FutureCop.Assets.Tests/ScriptTimerFramePhaseTests.cs:30-48`. Run a controlled RPNS store (31) on the loaded scene VM, advance the real frame, and verify both raw state and an opcode-18 read on that VM. Show that a same-frame trigger sees expiry, two players do not double-step, and a suspended solo map frame does not consume time. Distinguish a controlled script from shipped mission behavior.
- Removing the frame call must fail the integration test; changing `< 5` to `<= 5` must fail the boundary test. Restore byte-for-byte, rebuild and rerun green against the C expectations.
