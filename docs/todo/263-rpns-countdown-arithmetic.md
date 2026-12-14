## Problem

Countdown loads and stores work, but the four arithmetic operations discard their operands without updating the timer or returning its index. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 225-226,237-239,249-251,261-263,273-275,285-287: timer storage is in fifths; updates push `a`, not the timer value. Lines 178-194 pop operands; 408-415 implement push and return.
- `RpnsScriptVm.cs:219,372,381,384-394` initializes to -10 and scales loads/stores, but only session and script variables have arithmetic. `src/FutureCop.Game/PurchasePadSystem.cs:1753-1755` uses the VM return to gate timer actions.
- Port `src/FutureCop.View/LevelScene.cs:706,1292-1300` runs entity scripts through `src/FutureCop.Game/RpnsScriptVm.cs:266,287-305`. Operands are popped before dispatch; lines 428-436 explicitly leave this operation unimplemented and fall through without pushing.
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '83171200|831b1200|8483321200|8483361200' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probes below used the port's `tests/host/rpns-purchase/harness.c:158-184` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Implement decimal 23/27 (+5/-5) and 50/54 (+5*b/-5*b) on the raw countdown word with PS1 wrapping. Push the original index.

## Acceptance

- Starting each case at -10, C returns -1, -3, 2 and -6 respectively for `83171200`, `831b1200`, `8483321200`, `8483361200`. The trailing opcode 18 loads via the returned index.
- Match raw storage and return index separately, including a partially elapsed timer; do not round through a load/store pair.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.
