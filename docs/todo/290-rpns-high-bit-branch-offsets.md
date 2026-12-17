## Problem

Short forward branches cannot distinguish a signed displacement from an unsigned byte. A displacement of 128 must still move forward, measured from the operand itself.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:148,320-327` (`func_80069D68`) uses a byte pointer; op 20 shares op 8's addition on zero and otherwise skips the operand. `src/game/boot-frontend/gTickScriptTimers.c:55-56` branches on the VM result.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` runs `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:357-361` handles the two branches. `tests/FutureCop.Assets.Tests/RpnsOp47MessageQueryTests.cs:77-80` uses offsets 6 and 4. `git grep -inE '0880000000|801480000000|8114808600' -- tests` exits 1.
- PS1 `tests/host/leaf_thirty_harness.c:207-208,229` substitutes the VM for timer `@leaf 80049564`. The port's `tests/host/rpns-purchase/harness.c:97,261` has a 256-byte script buffer and calls the original VM. All three synthetic probes passed under QEMU.

## Task

Add complete hex rows to `tests/golden/rpns-extra-290.vectors` and asset-free production `Execute` tests with default arguments. Fill the 127 bytes after displacement `80` with zeros unless specified, then append `87 00`.

## Acceptance

- Prefixes `08 80` and `80 14 80` each return 7 in .NET and `tests/host/rpns-purchase/run.sh`.
- For `81 14 80`, replace the first two filler bytes with `86 00`. The nonzero condition falls through and returns 6.
- Advancing the branch base by one extra byte breaks the taken cases. Restore and rerun.
