## Problem

RPNS opcodes 14 and 15 discard the request instead of queueing it and returning the retail success value to the script. This is separate from the event producers at opcodes 12/13; audible effects are not part of this task.

## Evidence

- C: `src/game/gameplay-ai/gInterpretEntityScript.c:308-313` calls `gQueueEntityStreamRequest` (`func_80029A60`) with normal/priority mode and pushes the result. `src/game/boot-frontend/gQueueEntityStreamRequest.c:53-97` defines the mode-specific guards, the entity-tagged state-1 entry and the eight-slot wraparound. Only priority insertion into a non-empty queue stops the current stream before setting the entity state.
- C host: `tests/host/leaf_entity_harness.c:883`, `@leaf 80029A60`, covers guarding, enqueue order, preemption and a full ring.
- Port: `src/FutureCop.Game/RpnsScriptVm.cs:390-396` routes 14/15 to `default`; 12/13 already reach `ScriptEventRing` at `:323-330`. `git grep -nE '80029A60|gQueueEntityStreamRequest' -- src tools tests` on the base finds the VM comment, not an implementation. Todo 126 left this producer as a follow-up; PR #50 changes the ring consumer/gates but not this producer.

## Task

After PR #50 lands, wire both opcodes to an entity-tagged request producer on the same ring and push its 0/1 result. Preserve the C guards and ordering, including the stop and entity-state hooks. Do not copy the volume gate from the distinct 12/13 producers into this path. Leave playback outside scope.

## Acceptance

- Port the `@leaf 80029A60` cases for rejection, empty append, busy priority prepend, wraparound and the count limit; assert the tagged slot and hook order.
- Execute each opcode through `RpnsScriptVm` and show a subsequent operation consumes the returned 0/1. This test fails on the base. Do not claim that shipped missions exercise the path without a retail script reference.
