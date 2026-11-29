## Problem

The turret regression compares the port against a C# transcription of the PS1 math, so a shared
transcription mistake would pass on both sides.

## Evidence

- `tests/FutureCop.Assets.Tests/LinkedTurretTrackingTests.cs:300-447` contains a `Ps1` helper that
  follows the port implementation line for line.
- `tests/golden` holds no vector for `gUpdatePropTick` or `func_800600E8`.
- Raised as a note by the independent review of PR #32 (`fc-opus-expert`), finding 5; this breaks
  the both-repos rule used elsewhere in the suite.

## Task

Generate golden vectors for the turret tick and the acquisition function from the PS1 side for the
shipped inputs (CONFT records 18, 21, 26) and assert the port against those vectors.

## Acceptance

- Golden files exist under `tests/golden` and are produced by the PS1 reference path, not by hand.
- The regression fails when the port's tick math is altered by a single rounding step.
- Full Retail suite green.
