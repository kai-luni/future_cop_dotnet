## Problem

`gComputeEmitterColorRates` (`func_80043250`) computes the Q12 per-tick colour step of a kind-`0x5E`
particle emitter and, when a channel's step is negative, swaps that channel's start and end colour
bytes. The port has it (`PeriodicParticleEmitter.ComputeColorRates`,
`src/FutureCop.Game/PeriodicParticleEmitter.cs:516-565`) and calls it from `Setup` (`:475`), but no
test reads back `Unk96/Unk98/Unk9A` after an authored definition with different start/end colours —
`PeriodicParticleEmitterTests.cs:353` only asserts that a failed pool allocation leaves `Unk96` at 0.

## Evidence

- C: `src/game/renderer-scene/gComputeEmitterColorRates.c:45-85`. With `flags & 1` the three steps
  become `((a8F + a90 + a91) << 12) / a6` (sum mode), otherwise
  `(a92 - a8F) << 12) / a6` per channel; `a6 < 0x10` gives 0 for all three. Afterwards each
  negative step swaps that channel's pair (`a92`↔`a8F`, `a93`↔`a90`, `a94`↔`a91`).
- C host: `tests/host/leaf_extra_harness.c:983-1006`, marker `@leaf 80043250`, run by
  `tests/host/leaf_extra_test.sh` (unit list contains `80043250`). Pinned: start `(10,40,20)`,
  end `(26,24,20)`, `a6 = 64`, delta mode → steps `+1024, -1024, 0`, and only channel 1 swapped
  (`a90 = 24`, `a93 = 40`, channel 0 untouched); `flags = 1`, `a6 = 15` → all steps 0;
  `flags = 1`, `a6 = 54` → `4096` on all three channels.
- Port gap: `git grep -nE '80043250|ComputeColorRates' -- tests` prints nothing and exits 1.
  The fields are public (`Rgb0R` at `:285`, `Rgb1R` at `:288`, `Unk96` at `:291`, `UnkA6` at `:301`),
  so the test needs no new seam.

## Task

Add one test file (suggested `tests/FutureCop.Assets.Tests/EmitterColorRateTests.cs`) with the three
harness cases, driven through `PeriodicParticleEmitter.ComputeColorRates` on an instance whose
definition fields match the harness, and cite `@leaf 80043250`, `tests/host/leaf_extra_test.sh` and
`gComputeEmitterColorRates.c:45-85`.

## Acceptance

- Delta mode with start `(10,40,20)`, end `(26,24,20)`, `UnkA6 = 64` yields
  `Unk96 = 1024`, `Unk98 = -1024`, `Unk9A = 0` and swaps only the green pair.
- Sum mode with `UnkA6 = 15` yields three zero steps and no swap.
- Sum mode with `UnkA6 = 54` on the post-swap colours `(10, 24, 20)` yields `4096` on all three steps
  (the harness relies on the green swap of the first case, so the cases must run in that order or
  the green pair must be set explicitly).
- At least the sum-mode case is also asserted after the production `Setup` call on an emitter
  instance whose definition carries those colours, so `Setup` → `ComputeColorRates` is exercised and
  not only the method.
- The delta vector fails if `<< 12` becomes `<< 11`, the green endpoint swap is removed, or the
  delta branch subtracts the starting color from itself. The small-divisor vector fails if the
  threshold check is removed.
