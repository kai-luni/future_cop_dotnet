## Problem

Opcode 47 loses both the message-12 query and the callback result. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 372-378: zero `b` queries the current entity, otherwise `gSendMessageByTag(b,a)`; both push the return. Lines 178-194 pop operands; 408-415 implement push and return.
- `src/game/gameplay-ai/gRunEntityScript.c:40` passes the entity; `gSendMessageByTag.c:40-49` walks the unit list until the first match. PS1 `tests/host/leaf_hundred_a_harness.c:755-765` (`@leaf 8004DE80`) verifies duplicate order and misses. Port `src/FutureCop.Game/EntityLifecycle.cs:302,323` supplies the entity but `LevelScene.cs:706` discards it. `RpnsScriptVm.cs:415-422` dispatches commands, not synchronous queries.
- Port `src/FutureCop.View/LevelScene.cs:706,1292-1300` runs entity scripts through `src/FutureCop.Game/RpnsScriptVm.cs:266,287-305`. Operands are popped before dispatch; lines 428-436 explicitly leave this operation unimplemented and fall through without pushing.
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '82832f00' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probes below used the port's `tests/host/rpns-purchase/harness.c:158-184` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Carry the active entity through the scene callback and implement synchronous message 12 on self or the first matching unit in retail order. Push the signed callback result, or zero on a tag miss.

## Acceptance

- `82832f00` returns zero with the host tag stub (`harness.c:80`); this checks stack behavior only. Transfer the real leaf cases: tag 0xfedc, argument -32 returns -91 once; 0x1fedc and empty list miss.
- Run a zero-tag query through an entity script, verify the original receiver and arguments `(12, self, a, 0)` and consume the result in a branch. No queued command may substitute for the return.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.
