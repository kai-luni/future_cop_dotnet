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

## Acceptance

- New vectors come from the unchanged C units; `--emit` stays byte-identical.
- Each of the three mutations above makes a test fail afterwards.
- Existing 74 vectors stay unchanged, so the new scenarios are additive.

## Open

- The consolidated `a2e65a1` candidate reproduces all 112 checked-in C packet lines with the
  combined Retail suite green. The three per-branch mutations still need a run on that head.
