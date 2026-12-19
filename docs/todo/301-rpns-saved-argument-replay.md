## Problem

Opcode 5 must read the same saved caller word each time. Reusing the last popped operand or consuming the argument on first use can corrupt the second read even when a single tag query works.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:160,216-218,240-242` (`gInterpretEntityScript`, `func_80069D68`) saves `arg1`, pushes it on op 5 and stores `b` at variable `a` on op 32. `src/game/boot-frontend/gRetireEntity.c:54` passes a flag-derived bit. The timer suite `tests/host/leaf_thirty_harness.c:229` (`@leaf 80049564`, `gTickScriptTimers`) substitutes a VM stub at lines 207-208, not an op-5 oracle.
- Port `src/FutureCop.Game/EntityLifecycle.cs:389` passes the retirement bit via `src/FutureCop.View/LevelScene.cs:879,1592` to `src/FutureCop.Game/RpnsScriptVm.cs:354,419`.
- `git grep -nE 'arg1: -[0-9]' -- tests` exits 1. `tests/FutureCop.Assets.Tests/RpnsOp47MessageQueryTests.cs:70,197,204,213` uses op 5 as a query tag with zero and positive inputs. `tests/host/rpns-purchase/harness.c:261` fixes `arg1` at zero. Neither scenario compares successive signed reads separated by a store.

## Task

Exercise `05 83 20 05 00` in an asset-free `Execute` test and an isolated caller-argument probe against unchanged `func_80069D68` using `tests/host/rpns-purchase/run.sh` as the build reference. Use distinct initial variable contents and `arg2 = -1`.

## Acceptance

- For each retirement bit (0 and 1), variable 3 and the final result both equal the caller bit. Repeat with synthetic `arg1 = -65537` to detect narrowing, without claiming that retirement supplies that value.
- Compare both observations against C, check adjacent slots stay untouched and repeat on the same VM state with a different caller word.
- Clearing the saved argument after its first push fails the second observation for nonzero input. Restore and rerun.
