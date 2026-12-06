## Problem

In Precinct Assault the Sky Captain's tank counter on the HUD sometimes shows a negative value.
Retail keeps that counter as a count of live units, so it should never go below zero.

## Evidence

- Playtest by Kai, 2026-12-06, at PR #53 head `a79339b811e1ca3f8bd1e118754683cb9d93f4d2`
  (merged as `e7bfee7`). Mode: Precinct Assault. The map, the elapsed time and what happened just
  before the counter went negative were not recorded. Reported as intermittent ("sometimes").
- HUD path: `LevelScene.ScoreSession` (`src/FutureCop.View/LevelScene.cs:1855-1863`) shows
  `Count3 = GameSession[29]` (`RpnsVmState.SessionTanksP2`, `src/FutureCop.Game/RpnsScriptVm.cs:102-103`,
  "Player 2 active tank count") without any clamp.
- Retail writers of that word are the entity script opcodes in `gInterpretEntityScript`
  (`future-cop-lapd-ps1/src/game/gameplay-ai/gInterpretEntityScript.c:243-260`): op 21
  `gGameSession[a]++` and op 25 `gGameSession[a]--`. The scripts run from the retire path
  (`gRetireEntity.c:54`), the hover update (`gUpdateHoverEnemy.c:273`) and player hit damage
  (`gApplyPlayerHitDamage.c:95`), among 39 call sites.
- A negative count means the port runs more decrementing scripts than incrementing ones. Possible
  causes (all unverified): a death or retire script runs twice for one unit; a unit dies whose
  spawn never ran the incrementing script; or a decrement reaches a unit that was never counted.
  Lead: `CsacUnitSpawner.cs:585` `RunDeathScript(HoverEnemy o) { }` is an empty hook, so the
  script calls are not uniform across unit kinds.
- Existing tests do not show the counter's balance over a unit's lifetime. No test spawns a
  Sky Captain tank, destroys it and checks `GameSession[29]`.

## Task

1. Audit every port path that runs an entity script for Sky Captain (team 2) tanks: spawn,
   retirement, hit damage and the CSAC spawner hooks. Map each one to its C call site and record
   which RPNS ops it executes on `GameSession[29]`.
2. Find the imbalance, either from shipped PA mission data (`build/disc/files`) or with a
   production-path scene test that spawns and destroys tanks, and fix it at its C-mapped site.
   Do not clamp the HUD value: retail has no clamp, so a clamp would hide the defect.

## Acceptance

- A regression test drives the production path: the Sky Captain builds tanks, the tanks are
  destroyed (including the reported scenario if it is identified), and `GameSession[29]` stays
  equal to the number of live team-2 tanks and never drops below 0. The test fails when the fix
  is reverted.
- Each script call site in the port is mapped to its C line in the code or the PR.
- Full retail suite green; a playtest in Precinct Assault shows no negative tank counter.
