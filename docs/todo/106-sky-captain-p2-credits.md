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

## Parity audit

- **.NET vs PS1 — synthetic two-player state can still run solo economy.** `AttachSecondPlayer` does not change session shape (`LevelScene.cs:1177-1189`), while `BroadcastMessage6` always advances the Captain (`:1084-1092`) and the Captain copies its economy back into score 1 (`LevelSceneSkyCaptain.cs:505-513`). Retail enters strategy from the live type-37 tick (`gHandleStrategicDroneMessage.c:141-145`, `gUpdateStrategicDrone.c:227`); capture's solo score branch explicitly requires one player (`gTryCaptureObjective.c:216-232`). That score guard is not itself proof of the precise spawn/strategy gate.
- **Resolution.** Trace the retail type-37 load/activation from 1P and 2P mode setup before choosing the guard location. Route the verified mode into construction/tick instead of testing credit values or changing the P2 pad-bank offset. Coordinate with 100 and 118.
- **Reuse.** `drone-strategy.vectors` gives deterministic due-tick solo spend expectations; keep `PadScoreBankTests.PadFireReportsTheTargetPlayersBank` for the independent debit mapping.
- **New tests.** Start a genuine 2P session with no purchase and a strategy tick due; prove word 26 is unchanged. Use the same scripted conditions in 1P to prove the expected AI debit, and fail under removal of the actual session gate.

## Acceptance

- With both players registered and no purchase made, a frame with the strategy tick due leaves
  word 26 unchanged; the solo Sky Captain still spends normally.
- The new test fails when the session gate is removed; `PadScoreBankTests` and the full retail
  suite stay green.
