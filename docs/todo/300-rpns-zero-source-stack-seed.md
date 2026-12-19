## Problem

A zero damage source is a supplied operand, not the missing-source sentinel. Changing the entry condition to strictly positive would silently expose the fallback stack word instead.

## Evidence

- PS1 `src/game/gameplay-ai/gApplyEntityBaseDamage.c:129` passes `source` to `gInterpretEntityScript` (`func_80069D68`). `src/game/gameplay-ai/gInterpretEntityScript.c:170-176` seeds 1 and adds `arg2` only when nonnegative; lines 291-293 negate the popped truth value. `src/game/boot-frontend/gTickScriptTimers.c:55` instead passes -1. `tests/host/leaf_thirty_harness.c:229` (`@leaf 80049564`, `gTickScriptTimers`) stubs the interpreter at lines 207-208.
- Port `src/FutureCop.Game/EntityLifecycle.cs:310` forwards the source through `src/FutureCop.View/LevelScene.cs:879,1592`. `src/FutureCop.Game/RpnsScriptVm.cs:311-317,367,452` models the seed, logical NOT and addition.
- `git grep -nE 'RpnsScriptVm.Execute.*arg2: 0' -- tests` exits 1. `tests/FutureCop.Assets.Tests/RpnsNotOperatorTests.cs:20` uses -1; `tests/host/rpns-purchase/harness.c:261` fixes the corpus call to -1. Default NOT vectors cannot distinguish `>= 0` from `> 0`.

## Task

Compare the same terminated scripts with explicit source arguments on production `RpnsScriptVm.Execute` and unchanged `func_80069D68`. Use the port's `tests/host/rpns-purchase/run.sh` QEMU setup with a separate argument probe, not the fixed-argument vector reader. Hold `arg1` at zero.

## Acceptance

- `09 00` returns 1 with source 0, but 0 with -1 and with a positive source. Include another negative source to exclude a special case for -1 alone.
- `87 27 00` returns 7 with source 0 and 8 with -1. For a positive source assert the full source plus seven on both engines.
- An asset-free regression fails if the managed seed condition becomes `arg2 > 0`. Restore and rerun; no damage-system change.
