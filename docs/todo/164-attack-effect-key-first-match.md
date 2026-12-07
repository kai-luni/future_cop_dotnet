## Problem

The attack definition lookup must select the first active row on duplicate keys and compare the stored byte to the entire requested integer. Tests for unique keys and a count-limited miss would not catch switching to last-match lookup or truncating the request.

## Evidence

- C: `src/game/gameplay-ai/gFindEffectKeyIndex.c:32-42` (`func_8005FF70`) returns the first matching index below the active count, or `-1`. `tests/host/leaf_a2_harness.c:511-525` (`@leaf 8005FF70`) covers duplicate key 4, request `0x104`, unsigned key 200, active-count bounds and an empty active table.
- .NET: `src/FutureCop.Game/EnemyAttackScheduler.cs:25-33,65,136-142` uses the lookup in slot initialization and opcode `0x26`. `git grep -nE 'FindEffectKeyIndex|5FF70' -- tests` shows ordinary lookups and `tests/FutureCop.Assets.Tests/EnemyAttackSchedulerTests.cs:208` already pins the count guard. Keep those tests; the missing cases are first-of-two matching rows and no truncation of the requested key.

## Task

Transfer the overlapping-key and full-width comparison cases, exercising a real attack definition selection with distinguishable rows. Do not change the fallback policy for missing definitions.

## Acceptance

- Give both rows with key 4 different definition values and drive opcode `0x26` through the scheduler. Assert it uses the first row and installs that row's ammo gate. Reversing the search order must fail.
- Assert `FindEffectKeyIndex(table, 0x104)` does not match key 4 and key 200 is matched as unsigned when active. Cite `func_8005FF70` and retain the existing active-count regression.
