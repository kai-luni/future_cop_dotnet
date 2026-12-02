## Problem

The muzzle packet vectors cover the arithmetic that matters for the machine gun and the CONFT turret
ring, but several branches are never reached by the two shipped scenarios. A review mutation shows they
can be broken without a single test failing.

## Evidence

- Review finding on PR #43 (mutations X1, X2, X6 at head `c1011da`):
  - atlas table entry 4 (`BeamGeometry.cs:560`, `u` 75→74) survives: frames 3 and 4 are never drawn.
  - minimum ribbon width (`LevelScene.cs:3155`, clamp 3→2) survives: the clamp is never hit.
  - ring animation timer reload (`BeamGeometry.cs:428`, 20→19) survives: both time steps tested land on
    the same frame.
- The harness `tests/host/muzzle-draw/` already exists and emits 74 vectors; these gaps are scenario
  coverage, not harness coverage.
- Out of scope and correctly so (no Precinct Assault record uses them): ring flag `0x200`, the drag and
  gravity terms, and the `mode == 1` texture selection.

## Task

Extend `tests/host/muzzle-draw/` with scenarios that reach the untested branches instead of adding
assertions in the port: a ribbon whose particle chain runs through texture frames 3 and 4, a ribbon
vertex close enough to the camera to hit the minimum width, and a ring whose animation time steps
distinguish the timer reload from the frame advance.

## Parity audit

- **.NET vs PS1 — three test gaps, not evidence of three gameplay regressions.** `tests/host/muzzle-draw/run.sh:12-25` builds the original renderer and still passes the 74 checked-in vectors. `BeamGeometry.cs:428,560` and `LevelScene.cs:3155` are the unguarded timer, frame-table and width operations identified by the review mutations.
- **Resolution.** Append cases to the existing C emitter/ring runners rather than duplicating equations in C#. Keep the 74 old results byte-for-byte unchanged and keep out-of-scope branches out of this addition.
- **Reuse.** `tests/host/muzzle-draw/{ring,ribbon}.c` and `MuzzleEffectGeometryTests.FlatRingPacketsMatchTheOriginalRenderer` / `MachineGunRibbonPacketsMatchTheOriginalRenderer` are the shared-vector path.
- **New tests.** Force frames 3 and 4 and compare UVs; force projection at the minimum-width boundary and compare packet vertices; cross a tick where timer reload 19 versus 20 puts the ring on a different frame. Re-run each X1/X2/X6 mutation against its own new case, not just against an augmented packet count.
- **Unmerged candidate.** Local `task/104-116-117-muzzle` adds those cases in `a2e65a1`. The focused .NET suite passed at branch head `513f052` in a scratch copy. Reuse those additions, then verify the C generator and mutation results on the new integration base before closing.

## Acceptance

- New vectors come from the unchanged C units; `--emit` stays byte-identical.
- Each of the three mutations above makes a test fail afterwards.
- Existing 74 vectors stay unchanged, so the new scenarios are additive.
