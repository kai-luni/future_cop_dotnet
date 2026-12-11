## Problem

Collecting a health pickup restores the health word but does not refresh the HUD gauge state, so the gauge
stays at its damaged state and the next drop below the limit does not play the edge sound.

## Evidence

- Original: `src/game/gameplay-ai/gApplyPlayerResupply.c:163-169` writes the new value to `+0x1C`, calls
  `gSetEntityGaugeValue(obj->unkAC, 0, value)` and, when `+0x20 != 0` and the `0x40000` bit is clear,
  `gFlagQuartileChange(obj, old)`.
- Port: the resupply state raises `OnGaugeChanged` (`src/FutureCop.Game/WeaponPickups.cs:198-215`), which
  `LevelScene.cs:392-396` binds to a setter that only writes `unit.Health`; the gauge state machine
  (`OnPlayerGauge`, `LevelScene.cs:2375-2382`) is driven only by the damage and retire paths
  (`PlayerUnit.cs:158,218,239`).
- Data: CONFT pickup 3 carries the health bit.

## Task

Route the resupply write through the same gauge handler the damage path uses, preserving the original
write order and the `MaxHealth / 3` limit rule.

## Acceptance

- After damage below the limit, a pickup collected through the production pickup path sets the gauge state
  back to full, and the next drop below the limit plays the edge sound again.
- Removing the resupply gauge update turns the regression RED.
- Existing pickup, gauge and HUD tests stay green.

## Status

DONE: delivered by commit `260be54`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/PlayerResupplyGaugeTests.cs`.
