## Problem

`gApplyAttackCommands` (`func_8005FFB8`) and the queue compaction it depends on
(`gRemoveEntityCommand`, `func_8002A5B4`) are ported, documented and called from the
scheduler step — but no port test exercises either of them. The four-slot (op, arg) queue
walk and its "remove without advancing" contract are therefore unpinned: an off-by-one in the
compaction or a wrong stop condition would silently drop or replay a scripted attack command.

## Evidence

- Retail: `src/game/gameplay-ai/gApplyAttackCommands.c:61-108` — walks up to four (op, arg)
  pairs, stops at opcode 0, handles `0x1E` (flag `0x100`), `0x1F..0x23` (class/value) and
  `0x26` (definition switch), and removes every consumed slot **without advancing** the index
  so the compacted successor is re-examined in the same pass.
- Retail compaction: `src/game/gameplay-ai/gRemoveEntityCommand.c:40-58` — shifts
  `ops[i+1..3]`/`args[i+1..3]` down by one and clears the trailing opcode.
- Port: `src/FutureCop.Game/EnemyAttackScheduler.cs:90-104` (`RemoveEntityCommand`) and
  `:111-149` (`ApplyCommands`, with the `RemoveEntityCommand(script, i)` at `:148` and the
  definition switch). Called from the scheduler at `:168` and `:170`.
- C host coverage exists: `tests/host/leaf_gameplay_harness.c:108,251` and
  `tests/host/leaf_gameplay_test.sh:28` list `8005FFB8`; `tests/host/leaf_render_harness.c:650-652`
  pins the compaction (`func_8002A5B4`) as "removes command `index` from the 4-slot queue".
- Test absence proof: `rg -n 'ApplyCommands' --glob '*.cs' tests` matches nothing;
  `rg -n 'RemoveEntityCommand' --glob '*.cs' tests` matches nothing. The only port test that
  reaches the scheduler (`tests/FutureCop.Assets.Tests/EnemyAttackSchedulerTests.cs`,
  `TurretMathGoldenTests.cs:187`) never fills a non-empty command queue.

## Task

1. Add a regression test file that drives `EnemyAttackScheduler.ApplyCommands` through a
   non-empty queue: assert the class/value writes for `0x1F..0x23`, the flag set and clear for
   `0x1E` with arg 0 and non-zero, the definition switch for `0x26`, and that a trailing opcode
   `0` stops the walk.
2. Pin the "remove without advancing" contract: a queue of three consecutive recognised
   opcodes must consume all three in one call and leave the queue cleared, and a queue whose
   second entry is unrecognised must stop there without dropping the third.
3. Pin the compaction at the edges: removing index 0, index 2 and index 3 of a full queue
   yields the exact shifted contents and a zeroed trailing opcode, and removing from a
   one-entry queue clears it.
4. Drive at least one case through the real scheduler step (`EnemyAttackScheduler.Step`) with a
   turret owner that owns the queue, so the test proves the wiring and not only the helper.

## Acceptance

- The queue walk and the compaction each have a test that fails when the stop condition, the
  index handling or the trailing clear is altered.
- At least one assertion reaches the scheduler step, not only the static helper.
- Full `.NET` retail suite green, no assertion weakened.
