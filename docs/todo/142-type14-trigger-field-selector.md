## Problem

The type-14 contact path reads the record's match selector but only compares a target record ID for selector 2. For the other implemented retail selectors it skips the field predicate entirely.

## Evidence

- C: `src/game/gameplay-ai/gDispatchTriggerAttachmentEntity.c:104-120` calls `gTestEntityFieldMatch` (`func_8002F8B8`) on message 10 with the authored selector/value and the bit-2 player-slot gate. `src/game/gameplay-ai/gTestEntityFieldMatch.c:58-130` implements selectors 1–5, 7 and 8, including the selector-2 kind `0x15` veto, selector-7 partner check and the selector-8 kind remap. Selector 6/default does not assign `val` in the decompilation and is not specified here.
- C host: `tests/host/leaf_systems_harness.c:539`, `@leaf 8002F8B8`, pins the defined selectors and the player-slot gate.
- Port: `src/FutureCop.Game/PurchasePadSystem.cs:654-661,1070-1078` reads both fields but only applies the selector-2 ID guard, with a `TargetId == -1` bypass. `src/FutureCop.View/LevelScene.cs:1166` calls `TryTriggerPad`. `git grep -nEi 'MatchSelector|8002F8B8' -- tests` finds selector-2 fixtures but no regression for the other defined selectors. Todo 111 concerns activation input, not this predicate.

## Task

Route type-14 contact matching through a port of the defined `func_8002F8B8` cases, deriving the player-slot gate and compared values from the same state as the C. Do not invent behavior for selector 6/default or reuse a wildcard from another trigger type. Keep type-95 map zones and other callers out of scope.

## Acceptance

- Port the host vectors for the defined selectors and player-slot gate, naming `func_8002F8B8`.
- Drive a type-14 record with a defined non-2 selector through the production trigger path; a mismatch must reject a contact that the base accepts, and the matching contact must still pass. Identify any shipped record used by the test; otherwise make no claim of retail visibility.
