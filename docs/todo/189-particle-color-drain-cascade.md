## Problem

`gDrainParticleColor` (`func_80042864`) drains a three-stage budget of a particle segment
(`+0x17` second, `+0x16` first, `+0x15` total), cascading the remainder from stage to stage and
clamping the total at 0 instead of letting it go negative. The port has it
(`PeriodicParticleEmitter.DrainParticleColor`, `src/FutureCop.Game/PeriodicParticleEmitter.cs:1115-1140`)
and calls it from the particle chain tick (`:1057`), but no test covers it: a wrong cascade order
silently shortens or extends particle lifetimes and no existing test notices.

## Evidence

- C: `src/game/renderer-scene/gDrainParticleColor.c:37-65`. A zero total aborts; each non-zero
  stage absorbs up to its value and passes the remainder on (`second` → `first` → `total`); the
  total clamps at 0. The C's field names are `+0x15 total`, `+0x16 first`, `+0x17 second`.
- C host: `tests/host/leaf_extra_harness.c:890-904`, marker `@leaf 80042864`, run by
  `tests/host/leaf_extra_test.sh` (unit list contains `80042864`). Pinned: total 0 with
  first 8 / second 9 leaves second at 9; total 20, first 10, second 5 drained by 12 leaves second 0,
  first 3, total 20; a further drain of 30 leaves first 0 and total 0.
- Port gap: `git grep -nE '80042864|DrainParticleColor' -- tests` prints nothing and exits 1.
  The member is `internal static` and takes a `PeriodicParticleNode`
  (`src/FutureCop.Game/PeriodicParticleEmitter.cs:175-214`, fields `R`/`G`/`B`), so
  `InternalsVisibleTo` already lets the tests reach it.

## Task

Add one test file (suggested `tests/FutureCop.Assets.Tests/ParticleColorDrainTests.cs`) that
transfers the three harness cases to `PeriodicParticleEmitter.DrainParticleColor` via
`PeriodicParticleNode` instances, and cites `@leaf 80042864`, `tests/host/leaf_extra_test.sh` and
`gDrainParticleColor.c:37-65`.

## Acceptance

- Node with `R = 0` (the port's total field) and non-zero `G`/`B` is unchanged by any amount.
- `R = 20`, `G = 10`, `B = 5` drained by 12 leaves `B = 0`, `G = 3`, `R = 20`.
- A further drain of 30 on the same node leaves `G = 0` and `R = 0`.
- Also advance a live particle created by emitter setup and a burst in sum mode (`Flags8C & 1`).
  Choose a nonzero drain on the scheduled `(frame ^ index) & 3 == 0` step and assert the active
  node's color budget changes. This covers `AdvanceFrame` → `TickChain` at
  `src/FutureCop.Game/PeriodicParticleEmitter.cs:897-914,1053-1057`, not only the helper.
- Mutations that fail the test: swapping the `G`/`B` order, removing the total clamp (must not go
  negative or wrap as a `byte`), and removing the zero-total early return.
