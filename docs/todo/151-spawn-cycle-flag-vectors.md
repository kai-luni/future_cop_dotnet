## Problem

The existing occupancy vectors observe only column 10 of a two-node cycle in bank 0. They do not pin the cycle helper's write to the closing record's successor, the self-loop case, or isolation between the two banks.

## Evidence

- C: `src/game/boot-frontend/gMarkSpawnRecordChains.c` (`func_8003C590`) calls the cycle helper upon revisiting a tagged successor. `src/game/boot-frontend/gMarkSpawnCycleFlags.c:37-56` (`func_8003C500`) flags the successor before comparing the current record's ID against the stop ID. `tests/host/leaf_systems_harness.c:939-969` covers cycle detection and the bank selection, and `tests/host/leaf_fewmore_b_harness.c:304` (`@leaf 8003C500`) independently covers the helper's final write. The cycle detection harness stubs the helper; do not infer combined write counts from it.
- Port: `src/FutureCop.Game/MapObjectRegistry.cs:1461-1520` implements both functions and `:1530-1533` runs them on both banks during load. `git grep -nE 'MarkSpawnCycleFlags|MarkSpawnRecordChains' -- tests` finds no direct references, but `tests/golden/map-occupancy.vectors` contains `chain_mark_cycle_type5A`, exercised indirectly by `MapObjectRegistryTests.cs:310-327,362-370`. Keep that coverage.

## Task

Extend the existing load-path parity tests to observe the affected columns in both banks and the self-loop. Use records that cannot earn flag `0x4` through the independent per-record predicate, so the assertions isolate the cycle helper.

## Acceptance

- Load a closed two-node cycle and a self-loop through `FinishLevelLoad`; check the flag on every affected column, including the final successor. Include a same-column noncyclic control in the other bank and ensure its flag is unchanged.
- Cite `func_8003C590` and `func_8003C500`; moving the stop check ahead of the final write must fail the self-loop case. Keep the existing occupancy vectors green.
