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

## Parity audit

- **.NET vs PS1 — oracle gap, not a proven gameplay difference.** `LinkedTurretTrackingTests.ConftType8Turret_AcquiresLiveTargetThroughScheduler_TracksOverMultipleTicks_MatchingPs1` still uses a C# expectation. The retail scheduler precedes steering (`gUpdatePropTick.c:170-195`), and the acquisition target is written by `func_800600E8`; no checked-in vector covers that combined state change.
- **Resolution.** Export vectors from the unmodified C units with retail CONFT records 18/21/26, explicit frame deltas and inputs to stubbed dependencies. Compare target ID, yaw/pitch, derived basis and any clamp/turn state at the same tick boundary; do not generate expectations from the port.
- **Reuse.** The existing tracking and stale-target tests provide scene setup; `rotation.vectors` covers lower-level fixed-point rotation but is not a turret oracle.
- **New tests.** Add a C vector generator and a .NET comparison for acquisition/no acquisition, wraparound, clamped turn and rounding-sensitive input. Show one altered rounding step fails against the unchanged vector.

## Acceptance

- Golden files exist under `tests/golden` and are produced by the PS1 reference path, not by hand.
- The regression fails when the port's tick math is altered by a single rounding step.
- Full Retail suite green.
