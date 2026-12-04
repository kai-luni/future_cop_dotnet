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

## Open

- **First negative run (2026-12-03), not yet confirmed by a second run.** Checked and found no
  player-count gate on the spend: `G->f68 -= …` at `800336DC.c:690,712,729,739,752,770,783,794,813,827,842`
  has no `gPlayerCount` test; message 6 is broadcast by both frame drivers (`800271A4.c:180`
  solo, `80027510.c:228` split) through `func_800357C0`/`func_8003532C`; the cull passes
  `8004DF28`/`8004E248` are distance-only. Every `D_8009FA0C` (`gPlayerCount`) reference in
  `asm/us/main.s` resolves to 30 functions, none inside the drone cluster
  `0x800330E8-0x80035B7C`. Retail gates the Captain's **income** instead: `gPlayerCount == 1`
  at `8002D1A0.c:216` (capture) and `8002D664.c:185` (retire), and the HUD row at
  `80047F30.c:249`. Search forms used: `gPlayerCount`, `D_8009FA0C`, `gSinglePlayerEntity`,
  `D_8009F9EC`, `unk68`, `f68`, `0x68`, `0x25`, `0x37`, plus a resolved-address scan of
  `main.s` for `lui`/`lw` pairs.
- The second independent run failed on its provider's tool protocol and produced no verdict, so
  by the repo rule the negative is a hypothesis, not a blocker. A second run must either find
  the gate or confirm the above before this todo is marked `BLOCKED`.
- If the negative holds, the premise of this todo is wrong and the remaining options are: keep
  the `99` bank mapping and accept that the Captain debits P2's word exactly as retail does, or
  make a deliberate, clearly labelled port-only choice. Neither may be recorded as retail
  behaviour.
