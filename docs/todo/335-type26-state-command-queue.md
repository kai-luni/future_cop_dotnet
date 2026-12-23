Status: OPEN — pkg 1227 delivered (type-26 state-command queue; pkg 1227; task/1227-335 f4185cf, merge c644fae); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-335` (commit `f4185cf`, merge `c644fae`): type-26 state-command queue. Any
Task or Acceptance item not named above stays open.

## Problem

The type-26 actor has movement and scheduler code, but retail's four-slot `0x5A`/`0x5B` state-command queue is absent, so commands cannot drive the actor through the original production path.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `git grep -nE 'func_8002B4B4|gProcessType26StateCommands' -- src tests` returns nothing.
- Retail: `src/game/gameplay-ai/gProcessType26StateCommands.c:45-76` (`func_8002B4B4`) scans four command slots, stops at opcode zero, skips unknown opcodes, consumes handled slots without advancing the index, writes `+0x15F`, updates `+0x160`, and calls the state/countdown helpers. `gUpdateType26Actor.c:11` identifies its production caller relationship.
- C test: `tests/host/leaf_entity_r8_harness.c:277`, `test_8002B4B4`. Existing `CsacUnitSpawner.StepType26RetailMover` and `ArmyTypeHandler` do not implement this queue.

## Task

Add the bounded type-26 command queue and wire it into the existing actor update before the corresponding retail state/scheduler consumers. Share queue removal with other entity command users only where their C semantics actually match. Transfer handled, unknown, terminator, compaction, and consecutive-command cases; exclude unrelated type-26 AI residuals.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
