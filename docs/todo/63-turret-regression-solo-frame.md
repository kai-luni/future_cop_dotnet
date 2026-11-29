## Problem

The linked-turret regression drives `AdvanceSkyCaptain`, but the game runs
`AdvanceSoloFrame`, so turret tracking is only proven on a path the player never uses.

## Evidence

- `tests/FutureCop.Assets.Tests/LinkedTurretTrackingTests.cs:137,228,248,266,285` call
  `AdvanceSkyCaptain`; the menu path enters the level through `AdvanceSoloFrame`
  (`tools/FcMainMenu/MenuFlow.cs:468`).
- Mutation from the independent review of PR #32 (`fc-opus-expert`, finding 3): with those calls
  switched to `AdvanceSoloFrame`, acquisition still works for records 18, 21 and 26, but the
  record-26 pitch check then fails on tick 1 (expected pitch 1, got 0) — the Sky Captain candidate
  is republished after the drone moved inside the frame, so the test reads the target after the
  frame while the turret aimed at the pre-move position.

## Task

Run the turret regressions through `AdvanceSoloFrame` and compare each tick against the target
position that was valid when the scheduler ran (record it at scheduler time), instead of reading
the post-frame position.

## Acceptance

- Both turret tests pass on `AdvanceSoloFrame` and still fail when the scheduler step or the slot
  arming is removed.
- Full Retail suite green.
