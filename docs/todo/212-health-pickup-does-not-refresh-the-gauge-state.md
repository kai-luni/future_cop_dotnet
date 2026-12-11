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

## Verification and report

Full retail run (required):
FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" \
  FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39" \
  dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
Baseline 4681 passed / 0 failed / 0 skipped. Take the exit code on the line directly after the command.

Two commits on branch task/211 (one per TODO, conventional messages). For each TODO the mutation proof:
break the change, show the expected RED message, restore byte-identically (sha256 before/after), rebuild,
green. Worktree left clean; never push, merge or use --no-verify.

Report in English: commit SHAs per TODO, files with rationale, exact commands with exit codes and
Passed/Failed/Skipped, both mutation proofs, and anything unproven. State explicitly that your
LevelScene.cs diff stays inside the two regions named in the brief.
