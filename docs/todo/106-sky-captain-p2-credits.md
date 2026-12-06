## Status

NOT_A_DEFECT — two independent negative runs plus the `+0x64`/`+0x68` alias show retail has no
player-count gate on the Captain's spend; the drone's fixed-index debit on P2's word is original
behaviour. The port already matches it. See `## Open`.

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

## Open

- **Two independent negative runs (2026-12-03 and 2026-12-05) agree: retail has no
  player-count or player-slot gate on the Captain's spend.** No second run needs to be added.
  - First run: `G->f68 -= …` at `800336DC.c:690,712,729,739,752,770,783,794,813,827,842` has no
    `gPlayerCount` test; message 6 is broadcast by both frame drivers (`800271A4.c:180` solo,
    `80027510.c:228` split); the cull passes `8004DF28`/`8004E248` are distance-only. Every
    `D_8009FA0C` reference in `asm/us/main.s` resolves to 30 functions, none inside the drone
    cluster `0x800330E8-0x80035B7C`. Search forms: `gPlayerCount`, `D_8009FA0C`,
    `gSinglePlayerEntity`, `D_8009F9EC`, `unk68`, `f68`, `0x68`, `0x25`, `0x37`, plus a
    resolved-address scan of `main.s` for `lui`/`lw` pairs.
  - Second run (independent profile, 2026-12-05): confirmed the same debit sites and added that
    `gUpdateDroneStrategy.c:85,98` binds `G` to `gGameSession` (`D_8009FA94`) and `f68` to its
    `+0x68` word, that `gHandleStrategicDroneMessage.c:141-145` gates message 6 only on entity
    state 5, and that `gUpdateStrategicDrone.c:217-227` calls the strategy on the embedded AI
    timer without a count check. It also found the only `gPlayerEntities` use in the function
    (`:563`) sets a pursuit target, not a spend gate.
- **Why the premise is wrong (structural, found while adjudicating the two runs):** `G->f68` at
  `D_8009FA94+0x68` *is* the second score word. The session struct declares
  `u8 pad00[0x64]; s32 unk64[2];` (`gTryCaptureObjective.c:74-77`), so `unk64[1]` sits at `+0x68`.
  Retail's capture writes that word by hard-coded index in 1P (`m->unk64[1]++`, `:218`) but by
  slot in 2P (`m->unk64[(*p)->unkAC->unkC1]++`, `:229`). The drone's eleven debits write the
  fixed `+0x68` word in both modes, so in a two-player session it necessarily spends whichever
  player owns index 1. That is the original's behaviour, not a port defect.
- The port already mirrors this: `MatchScore.Score` is indexed by `+0xC1`
  (`CaptureObjective.cs:450-451, 537-539`) and `LevelSceneSkyCaptain.cs:506-513` copies
  `Score[1]` to and from `Economy.F68`. No change was made.
- Consequence for this todo: the acceptance line "a frame with the strategy tick due leaves word
  26 unchanged" describes a port-only deviation, and "the new test fails when the session gate
  is removed" presumes a gate that does not exist. Both are obsolete, as in todo 108.
- Reopen only if a retail playtest shows player 2's balance surviving an AI debit: then the
  difference would have to come from the *income* side, where retail really does gate on
  `gPlayerCount == 1` (`8002D1A0.c:216` capture, `8002D664.c:185` retire, `80047F30.c:249` HUD).
  That would be a new todo about the income path, not about this spend path.
