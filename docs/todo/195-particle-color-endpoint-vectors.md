## Problem

The periodic emitter tests cover initial color rates and sum-mode drain. They do not pin the separate color endpoint step: clamp mode latches completed channels, while ping-pong mode toggles direction at each endpoint.

## Evidence

- C: `src/game/gameplay-ai/gStepParticleColor.c:28-75` (`func_800428FC`) clamps each channel independently and updates the low or high bits of the particle's flag byte according to emitter mode. `tests/host/leaf_extra_harness.c:928-950` (`@leaf 800428FC`, `tests/host/leaf_extra_test.sh`) checks mixed upper/lower clamps and two opposite blue endpoint crossings.
- Port: `src/FutureCop.Game/PeriodicParticleEmitter.cs:1142-1213` implements the step. The production chain selects it for non-sum modes and reads the direction or completion bits at `src/FutureCop.Game/PeriodicParticleEmitter.cs:1053-1071`.
- `git grep -nE '800428FC|StepParticleColor([^[:alnum:]_]|$)' -- tests` has no matches. `tests/FutureCop.Assets.Tests/ParticleColorDrainTests.cs:160-193` tests the sum-mode branch, not the endpoint flags. Todos 188/189 delivered rate initialization and drain; PR #62 changes owner transform/placement and pool admission, not these color branches.

## Task

Transfer the C endpoint vectors to `StepParticleColor` and add a frame-path assertion for ping-pong direction. Use `Setup` and `OnMessage(0)` to produce the live node in the frame-path case, as in the existing drain fixture, with a nonzero blue rate and enough life for consecutive scheduled color steps.

## Acceptance

- With bounds `(10,20,30)` to `(50,60,70)`, clamp mode takes `(45,25,50)` and deltas `(+10,-10,+5)` to `(50,20,55)` and flags `0x03`.
- In ping-pong mode, starting blue at 65 with clear flags, `+10` takes blue to 70 and flags to `0x20`; `-50` takes it to 30 and clears that bit. Changing XOR to OR fails. Cite `func_800428FC`.
- In the production-frame case, after reaching the upper blue endpoint the live particle moves toward the lower endpoint on its next scheduled color step without manually setting its direction bit. Removing the direction-bit read from `TickChain` fails this assertion.
