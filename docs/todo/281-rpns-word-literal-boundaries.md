## Problem

An embedded zero in a four-byte RPNS constant is data, not the end of the script. A decoder could return a plausible word but resume at the wrong byte. Pin both the signed word and the next instruction.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:210-215,346-348` consumes four bytes most significant first for op 4; op 39 adds the next operand. `src/game/boot-frontend/gTickScriptTimers.c:55-56` runs these scripts through the interpreter.
- Port `src/FutureCop.Game/RpnsScriptVm.cs:350-352,452,497` (`Execute`), called by `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751`. `git grep -inE '04ff00817e00' -- tests` exits 1. The 17 purchase rows counted by `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:55` are not this embedded-zero pair.
- Original `gInterpretEntityScript` / `func_80069D68` is a whole VM, not a standalone `@leaf`. PS1 `tests/host/leaf_thirty_harness.c:207-208` substitutes it. The port's `tests/host/rpns-purchase/run.sh:26-44` links the real C; the synthetic inputs below passed its QEMU harness via stdin.

## Task

Add a dedicated word-literal theory against production `RpnsScriptVm.Execute` with default arguments. Replay the same hex through the unchanged C harness alongside its normal rows. Keep the synthetic inputs separate from the disc purchase corpus.

## Acceptance

- `04ff00817e00` returns `-16744066`; `04ff00817e812700` returns `-16744065` in both engines. No script variable changes.
- Reversing byte order or consuming one byte too few fails the new checks. Restore and rerun. No claim that this constant occurs on disc.
