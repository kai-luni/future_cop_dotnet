## Problem

Only the player walker can capture an outpost. Retail lets AI units, the strategic drone
and carriers capture as well, and the drone capture has its own scoring branch in the
port that is therefore unreachable.

## Evidence

- Retail `gTryCaptureObjective.c:140-152`: player types `1` and `0x12` (the latter through
  its `+0xB4` carrier pointer) must pass the special-press gate, while types `5` and
  `0x25` (AI units, strategic drone) capture without that gate; `:156-195` then checks an
  octagonal distance (linear-only for `0x25`).
- Port: `src/FutureCop.View/LevelScenePlayerCapture.cs:24` creates exactly one candidate,
  `new CaptureCandidate(Actor.Id, 1, _playerTeam, ...)` - type `1` hardcoded - so only the
  walker is ever offered.
- The consequence is visible in the scoring code: the 1P drone branch of
  `MatchScore.RecordCapture` (`CaptureObjective.cs:521-547`) contains a path that the
  production frame can never reach.

## Task

1. Offer the walker, AI units of type 5, the type-25 drone and type-12 carriers as capture
   candidates, applying the special-press requirement only where retail does.
2. Keep the octagonal distance test as is and use the linear variant for the drone.

## Acceptance

- A golden test captures an outpost with an AI unit standing on it, and with the drone,
  producing the same team/score writes as retail.
- Regression test fails when the AI candidate list is empty; full retail suite green.

## Open

- The 1P drone branch of `RecordCapture` is the acceptance hook for the drone case.
