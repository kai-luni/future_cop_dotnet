## Problem

Opcode 10 consumes the index but drops the signed byte result. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 15,294-307: `gRandomTable[a]` is an `s8` read, distinct from opcode 11. Lines 178-194 pop operands; 408-415 implement push and return.
- `src/game/boot-frontend/gInitializeMissionModule.c:152-159` clears 128 bytes at `D_800A8540`. The port implements the other table and PRNG at `RpnsScriptVm.cs:333-347`. `git grep -n gRandomTable -- tests` finds the host declaration at `harness.c:15`, not a managed lookup.
- Port `src/FutureCop.View/LevelScene.cs:706,1292-1300` runs entity scripts through `src/FutureCop.Game/RpnsScriptVm.cs:266,287-305`. Operands are popped before dispatch; lines 428-436 explicitly leave this operation unimplemented and fall through without pushing.
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '830a00' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probes below used the port's `tests/host/rpns-purchase/harness.c:158-184` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Read the mission table with sign extension and push the result. Preserve the mission reset boundary and leave opcode 11 and the primary random cursor alone.

## Acceptance

- `83 0A 00` returns 0 on the cleared C table, not the initial stack word 1. Repeat after mission reset.
- Compare a signed high-bit byte against the original C with equivalent controlled table inputs; check stack depth through a following expression and verify no PRNG advance.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.
