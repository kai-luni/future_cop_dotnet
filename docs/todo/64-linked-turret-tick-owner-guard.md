## Problem

The linked-prop tick skips nothing when `obj + 0x28` is zero, although retail bails out of the
whole turret tick in that case.

## Evidence

- Retail: `0x8002CC60-68` returns before the scheduler and steering when `obj + 0x28` is zero.
- The port's `StepRetailMover` path (`src/FutureCop.Game/CsacUnitSpawner.cs:342-350`) has no such
  guard.
- Raised as a note by the independent review of PR #32 (`fc-opus-expert`), finding 4; the reviewer
  did not establish whether the field is always non-zero for shipped type-8 props.

## Task

Either port the guard, or show from the shipped CONFT type-8 records and the init path that
`+0x28` is always non-zero for these props and document that in the code.

## Acceptance

- The guard is present and covered by a regression, or the always-non-zero claim is backed by a
  cited retail fact and recorded next to the tick.
- Full Retail suite green.
