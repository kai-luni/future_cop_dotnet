## Problem

The army player view resolves the player's class byte with a silent `?? 0` fallback. If the type-1
mission record is missing or the id does not match, the view publishes class 0 for that player
without any diagnostic, and class-filtered turrets then ignore the player. Retail has no such state,
so the fallback hides a broken record source instead of reporting it.

## Evidence

- `src/FutureCop.View/LevelSceneArmy.cs:106`:
  `MissionEntities.Load(_file).FirstOrDefault(r => r.Type == 1 && r.Id == id)?.Team ?? 0`.
- The player's own type-1 record is the retail source of `obj+0x18`; a player without it cannot
  exist in the original, so the fallback is unreachable for valid data.
- Found in the PR #37 review at `87ddbeb` (non-blocking). The class-filtered acquisition itself is
  covered by `tests/FutureCop.Assets.Tests/ArmyPlayerClassTests.cs`.

## Task

Keep the behaviour, remove the silence: make the missing-record case observable (a debug-level
diagnostic or an assertion in test builds, consistent with how the repo reports other missing
fixtures) and add a regression that a player without a matching type-1 record does not silently
publish a class the mission does not contain. Do not change the class value used for valid records.

## Parity audit

- **.NET vs PS1 — port-only diagnostic gap.** The fallback remains in `LevelSceneArmy.cs:106`. Retail initialises the entity from its spawn record (`gInitEntityBase.c:119-135`) and acquisition reads the live class/team (`gFindTargetEntity`); an unmatched lookup in a separate mission record list is specific to the port. No discrepancy is shown for valid CONFT records.
- **Resolution.** Retain the current fallback, but emit a diagnostic with the mission and actor ID on lookup failure (preferably once per missing actor). Do not change class filtering or promote malformed data into a new supported retail state.
- **Reuse.** `ArmyPlayerClassTests.ConftTurretsAcquireThePlayerWhoseRecordMatchesTheirSearchClass` guards the valid path. There is no retail test to transfer for the missing-record fallback.
- **New tests.** Inject an unmatched actor record ID, assert class 0 and a visible diagnostic, and use a real record as the negative control for the warning.

## Acceptance

- A missing type-1 record produces a visible diagnostic in the test run and no change for valid
  records; the existing acquisition test stays green.
- The regression fails if the diagnostic is removed.
- Full retail suite green, no skips.
