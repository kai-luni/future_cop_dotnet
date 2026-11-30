## Problem

Registering a second player does not stop the solo Sky Captain strategy from spending out of
player 2's score word. In split screen the AI tick can debit word 26 before the pad fire does,
so player 2 loses credits the AI never had a claim on.

## Evidence

- Observed while implementing todo 99: in the CONFT scene with both players registered, the first
  frame reduced player 2's balance from 61 to 58 before the pad debit; deferring the AI strategy
  tick removed that unrelated debit (`tests/FutureCop.Assets.Tests/PadScoreBankTests.cs`,
  `src/FutureCop.Game/PurchasePadSystem.cs` — the bank mapping added for `99`).
- The retail side gates the drone/Csac strategy on the active session shape rather than on the
  score word; the port's Sky Captain spend path has no equivalent gate.

## Task

Find the retail gate for the solo drone strategy in a two-player session and apply it to the
port's Sky Captain spend path. Do not change the pad bank mapping from `99`.

## Acceptance

- With both players registered and no purchase made, a frame with the strategy tick due leaves
  word 26 unchanged; the solo Sky Captain still spends normally.
- The new test fails when the session gate is removed; `PadScoreBankTests` and the full retail
  suite stay green.
