## Problem

In split screen, a pad fire by player 2 reports the score delta of player 1's bank. The
transformation is correct - the script deducts player 2's word - but the reported
`ScoreBefore`/`ScoreAfter` of the fire are read from the wrong slot, so any HUD, log or
test that trusts the result shows the wrong player's money.

## Evidence

- Retail: the pad script receives the target id as `arg2`
  (`gUpdateMapZoneTriggers.c:108`, `id & 0x7FFF`) and consequently operates on the score
  word of the player that owns the pad - word 25 for player 1, word 26 for player 2
  (`gDrawInGameHud.c:38-44`, `score[player->valuec1]`).
- Port: `src/FutureCop.View/LevelScene.cs:781` carries the comment that the score slot
  "stays the P1 bank", and `PurchasePadSystem.cs:951,1029` default the session score slot
  to `SessionScoreP1`.
- The deduction itself is right: `PurchasePathTests` covers slots 25 and 26 through the
  script VM.

## Task

1. Derive the session score slot from the pad's target record (ids 12 and 16 in
   CONFT.MIS map to player 1 and player 2) instead of defaulting to the P1 bank.
2. Keep the existing script deduction untouched.

## Acceptance

- A player 2 pad fire reports the word-26 delta before and after the purchase; a player 1
  fire still reports word 25.
- `PurchasePathTests` stay green; a new test pins the player 2 case; full retail suite
  green.

## Open

- The CONFT pad-fire regression and `PurchasePathTests` pass in an in-process xUnit
  run. The required full VSTest retail run is still unverified: the sandbox denies
  VSTest's loopback socket.
