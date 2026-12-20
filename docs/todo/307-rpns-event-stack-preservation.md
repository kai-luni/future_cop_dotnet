## Problem

The event ring can contain the right requests even when an append or queue instruction leaves its argument on the script stack. A following script expression would then consume an event ID instead of the earlier operand.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:184-186,314-319,414-415` (`gInterpretEntityScript`, `func_80069D68`) consumes one word per event and pushes neither result. `tests/host/leaf_century_d_harness.c:320,326-328` (`@leaf 800298EC`, `gAppendScriptEvent`) checks the appended slot; `tests/host/leaf_ui_r4_harness.c:317,436-439` (`@leaf 80029974`, `gQueueScriptEvent`) checks head, count and queued slot.
- Port `src/FutureCop.View/LevelScene.cs:972` installs the ring. `src/FutureCop.Game/RpnsScriptVm.cs:330-333,387-394,494-495,502` calls the ring and observers, then returns the stack top at termination.
- `git grep -nE '0x97, 0x91, 0x0C|97910c' -- tests` exits 1. `tests/FutureCop.Assets.Tests/ScriptEventRingTests.cs:225-236` checks both slots, head, count and states but discards the return. `tests/host/rpns-purchase/harness.c:79-80` records only the append ID.

## Task

Add asset-free VM comparisons with a live managed ring and ordered observers. In a separate QEMU probe of unchanged `func_80069D68`, record both event calls at the `func_800298EC` and `func_80029974` boundaries. Compare the trace and return, not stubbed ring internals.

## Acceptance

- Use the existing screen 4, voice 1 ring setup. `97 91 0C A2 0D 00` must append 0x11 then queue 0x22 exactly once each and return 23 in both engines. Preserve the managed two-slot assertions.
- Also run each instruction alone above a distinct sentinel on a fresh ring. Verify that making either instruction push its event ID fails the corresponding return check even if the ring still looks correct. Restore and rerun.
