## Problem

When a second valid Cfun request loads, the port appends its timers but replaces their bytecode buffer. An earlier timer can then execute the later request's script. Retail publishes a single table per load. This is a multi-request regression case, not a claim that a shipped mission contains two Cfun requests.

## Evidence

- PS1 `b0b3084d`: `src/game/memory-resources/gLoadQueuedAssets.c:124-126,200-202,234` dispatches each Cfun request. `gLoadScriptTimers` (`func_80049420`, `src/game/memory-resources/gLoadScriptTimers.c:74-96`) overwrites `gScriptTimerTicks` and `gScriptTimerCount` before scaling entries and rebasing offsets to that request's tEXT. `gTickScriptTimers` (`func_80049564`, `src/game/boot-frontend/gTickScriptTimers.c:44-59`) reads only that pair.
- `tests/host/leaf_engage_harness.c:907-946`, `test_script_timers`, `@leaf 80049420` pins publication, periods `7 -> 35` and `-3 -> 15`, and one draw. `tests/host/leaf_thirty_harness.c:229-257`, `test_script_timers`, `@leaf 80049564` checks expiry and repeat consumption. Neither case alone exercises two loads.
- Port `53e9b96e`: `src/FutureCop.View/LevelScene.cs:1177-1179,2625-2630` loads and ticks the pad system. `src/FutureCop.Game/PurchasePadSystem.cs:627-630,694-745,838-842` keeps one list across requests but assigns `timerBytecode` per request; `src/FutureCop.Game/PurchasePadSystem.cs:1766-1787` interprets all offsets against that last buffer.
- `git grep -nE 'gScriptTimerTicks|[Mm]ultipleCfun|[Ss]econdCfun' -- tests` exits 1. `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:842-848,1128-1158` builds multiple **entries** under one Cfun header, not two publications.

## Task

Replace the active entries and their bytecode together on each accepted Cfun load. Keep the original load walk and random draws, including those for requests later superseded. Do not change command routing or timer expiry semantics.

## Acceptance

- Extend the existing synthetic mission shape: one RPNS pool, two distinct matching SHDR/SDAT request pairs with their own tFUN/tEXT IDs. Use the leaf's two periods for A, then a single finite timer for B. Use valid offsets into both buffers and observable, different VM actions. Assert only B's entry survives `LoadFromMission`, with B's offsets and correct initial phase; compare the next RNG word with a control accounting for A's positive-period draw.
- Run `TickScriptTimers` through zero and one tick beyond. Only B's action fires, exactly once; verify the VM write and count. Reverse the requests and check both A entries replace B. A second request rejected by its load script must leave the first table and buffer intact.
- Reintroducing append-only loading must fail the count and execution witness. Restore exactly, rebuild and rerun green. Document which cases extend the single-load C harness.
