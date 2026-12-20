## Problem

A marker can recolour correctly even if the VM narrows every team command to byte values before dispatch. The raw team callback must receive a signed word, and the command must leave the preceding stack value intact.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:184-196,386-388,414-415` (`gInterpretEntityScript`, `func_80069D68`) consumes three words for op 58 and calls `gSendCommandByTeam(c,b,a)` without pushing. `src/game/boot-frontend/gSendCommandByTeam.c:43-44` forwards to matching nonzero IDs. `tests/host/leaf_hw_free_a_harness.c:1314,1332-1336` (`@leaf 8004DDF4`) checks two recipients and a first payload of -777 downstream.
- Port `src/FutureCop.Game/RpnsScriptVm.cs:330-341,471,494-495,502` dispatches before `src/FutureCop.View/LevelScene.cs:1054-1061` distinguishes marker byte conversion from other recipients.
- `git grep -nE '0x97, 0x81, 0xCC|9781cc' -- tests` exits 1. `tests/FutureCop.Assets.Tests/Type35MarkerEntityTests.cs:194-202,215-226` uses a positive byte payload and discards both VM returns. `tests/host/rpns-purchase/harness.c:85` has an empty team stub.

## Task

Record op 58 at `OnCommandByTeam` and in a recording `func_8004DDF4` stub around unchanged `func_80069D68` under QEMU. Keep this asset-free and separate from op 57 group dispatch and recipient-specific conversions.

## Acceptance

- With default arguments, `97 81 CC 01 01 3A 00` must deliver exactly `(1, 0x4C, -2)` once and return 23 on both engines. No group or tag callback may fire.
- Repeat with a different sentinel and positive payload above 255. A byte cast before dispatch must fail the tuple; an extra push must fail the return assertion. Restore and rerun.
