## Problem

Every player candidate in the army attack world carries player 1's team as its class, so a
second player is never matched by the turrets that search for it.

## Evidence

- `src/FutureCop.View/LevelSceneArmy.cs:107-108` publishes `Type18 = 1` for every player view.
  The doc comment claims it is the player record's team.
- `CONFT.MIS` record 12 (player 1) is team 1 and record 16 (player 2) is team 2.
- Turrets search by class: CONFT type-8 records 18 and 21 search class 1, record 26 searches
  class 2 (`tACT` descriptor at `+0x24`, mode 3 = line of sight).
- Consequence in two-player mode: the team-2 turrets target their own player, and the class-2
  turrets never see player 2. The pre-PR hardcoded `1` had the same defect but was inert.
- Found by the independent review of PR #32 (`fc-opus-expert`), finding 2.

## Task

Look up each player id's own type-1 record team and publish that as the candidate class, instead
of copying player 1's value to every player view.

## Acceptance

- A two-player regression shows a class-1 turret acquiring player 1 and not player 2, and a
  class-2 turret acquiring player 2 and not player 1.
- Single-player behaviour and the existing army/scheduler tests are unchanged; full Retail suite green.
