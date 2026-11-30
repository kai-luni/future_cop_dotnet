## Problem

Buying a unit and capturing a base give no sound at all. Retail plays a short accept or
deny beep, and that beep is the only confirmation besides the score counter. The port
computes the id correctly and every caller throws the result away.

## Evidence

- Retail: the pad script stores `63` (accept) or `73` (deny) into session word 60 with VM
  op 30 (`gInterpretEntityScript.c:234-236`, pointer bound in
  `gBindGameSessionPointers.c:48`); `gUpdateFrameCloseHud.c:45` calls
  `gPlayPendingSessionSoundEffect` (`func_80049260`, `:28-34`), which plays the id once
  and clears it.
- Port producer: `src/FutureCop.Game/RpnsScriptVm.cs:112,115` define
  `SfxPurchaseAccepted = 63` / `SfxPurchaseDenied = 73`; the value lands in
  `VmState.SessionPointerBank[3]` (`RpnsScriptVm.cs:315`) and is surfaced as
  `PurchaseResult.SfxId` (`PurchasePadSystem.cs:1071-1077`).
- Port consumer: none. `git grep -n "\.SfxId" -- src tools` is empty (tests only),
  `LastFire` is read only in tests, and the three call sites discard the result
  (`LevelScene.cs:782` statement-discarded, `:877` and `:924` assigned to `_`).

## Task

1. Play `PurchaseResult.SfxId` once per pad fire through the non-positional mixer entry,
   mirroring the frame-close consume in retail (play then clear).
2. Cover the capture path too: the outpost post-capture script writes the same word, so
   route it through the same hook instead of only the purchase result.

## Acceptance

- A pad fire with sufficient score plays 63 and a denied fire plays 73 in
  `tools/FcMainMenu`; capturing a CONFT outpost plays 63.
- Regression test fails when the play call is removed; full retail suite green.
