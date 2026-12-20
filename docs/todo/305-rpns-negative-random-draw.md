## Problem

A negative op-11 operand requests a draw. Treating a negative random word as unsigned before taking the remainder can still pass a range-and-variation test but change script decisions.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:297-307` (`gInterpretEntityScript`, `func_80069D68`) takes one `func_80019668` draw and folds its sign before the remainder. `tests/host/leaf_hundred_a_harness.c:89-101` (`@leaf 80019668`, `gAdvancePrimaryPrng`) checks generator taps, cursor and state, not this conversion.
- Port `src/FutureCop.View/LevelScene.cs:963` initializes the VM stream; `src/FutureCop.Game/RpnsScriptVm.cs:274,371-384` binds and consumes it. `git grep -nE 'RandomSource = .*-[0-9]' -- tests` exits 1. `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:879-886` checks range and variation over 16 draws. `tests/host/rpns-purchase/harness.c:77` returns zero. The lookup-wrap control in #302 tests source selection, not negative draw conversion.

## Task

Add a deterministic asset-free comparison at the interpreter boundary. Feed the same signed sequence through `RandomSource` and a recording `func_80019668` stub in an isolated QEMU probe of unchanged `func_80069D68`. Do not change the generator or table initialization.

## Acceptance

- Execute `01 09 0B 00` (bound -10) repeatedly with draws -27, 27 and -43. Compare results 7, 7 and 3 and the cumulative draw count after every call on both engines.
- A bound of -1 must still consume one draw and return zero. Preserve the opcode table. Exclude signed-minimum overflow from this fixture.
- Replacing the sign fold with unsigned remainder must fail the negative case. Restore and rerun.
