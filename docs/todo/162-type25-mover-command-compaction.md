## Problem

Type-25 mover commands have a tested single-direction change, but no regression pins the handling of multiple queued direction changes interleaved with commands the mover must keep. This is separate from the type-26 rail mover queue.

## Evidence

- C: `src/game/gameplay-ai/gProcessMoverCommands.c:36-49` (`func_8002F280`) scans four opcode/argument pairs, sets the direction on `0x50`, and compacts after consumption. `tests/host/leaf_century_d_harness.c:431-462` (`@leaf 8002F280`) covers mixed, full and all-unknown queues.
- .NET: `src/FutureCop.View/LevelScene.cs:669-675` routes the live script command to `MoverObject`; `src/FutureCop.Game/MoverObject.cs:221-241,301,398-412` exposes the queue and processes it during the mover tick. `git grep -nE 'ProcessMoverCommands|2F280|MoverObject.DirectionCommand' -- tests` finds the single-command case at `tests/FutureCop.Assets.Tests/MoverEndSoundTests.cs:82-84`, not the original mixed/full cases.

## Task

Transfer the missing C queue vectors using the type-25 production enqueue and update paths. Keep sound, path placement and type-26 handling out of scope.

## Acceptance

- Enqueue direction 9, unknown opcode `0x11` with argument 3, then direction 5. After one update, direction is 5, the unknown pair is intact in slot 0, and later opcodes are empty.
- Cover four consecutive direction commands and an all-unknown full queue. Check that the last handled pair wins and no unhandled pair disappears. Advancing the scan after compaction must make the consecutive case fail. Cite `func_8002F280`.
