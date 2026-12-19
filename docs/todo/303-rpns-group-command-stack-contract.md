## Problem

A group command can reach the expected units yet leave an extra word on the VM stack or truncate a signed value before dispatch. Checking a prop's visible reaction alone cannot distinguish these failures.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:184-196,389-391,414-415` (`gInterpretEntityScript`, `func_80069D68`) pops three words for op 57, calls `gSendCommandByGroup(c,b,a)` and does not push a result. `src/game/boot-frontend/gSendCommandByGroup.c:43-44` filters and forwards. `tests/host/leaf_fewmore_b_harness.c:454` (`@leaf 8004DD68`) covers that downstream router, not the VM stack.
- Port `src/FutureCop.Game/RpnsScriptVm.cs:330-341,470,494-495,502` dispatches to `src/FutureCop.Game/PurchasePadSystem.cs:500-511`. This is the entity group callback, not op 61's spawner group.
- `git grep -nE 'OnCommandByGroup' -- tests` exits 1. `tests/FutureCop.Assets.Tests/LinkedPropPlacementTests.cs:683` runs group 32, kind 45, value 1 but discards the return. `tests/host/rpns-purchase/harness.c:84` has an empty `func_8004DD68` stub.

## Task

Add an asset-free VM boundary regression. Record the raw callback before recipient filtering and compare with a recording `func_8004DD68` stub in an isolated `tests/host/rpns-purchase/run.sh`-style QEMU probe of unchanged `func_80069D68`. Do not change group routing.

## Acceptance

- With default arguments, synthetic `97 A0 AD 01 01 39 00` delivers exactly one `(32,45,-2)` and returns the underlying sentinel 23. Compare the tuple and return on both engines.
- Repeat with a different sentinel and positive value. Assert no tag, team or spawner dispatch. Do not rely on any entity accepting a negative payload.
- A spurious result push fails the sentinel assertion; narrowing the payload to an unsigned byte fails the tuple. Restore and rerun.
