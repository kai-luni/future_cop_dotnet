## Problem

The ported retail `+0x28` gun-model guard is only pinned on one of its two halves. A mutation that
removes only the tick half (`LinkedTurretPlacement.Tick` still runs while the scheduler step is
suppressed) leaves the whole suite green, so a future edit can silently reintroduce steering for a
linked turret whose gun model is absent.

The guard itself is correct and shipped in PR #37 (commit `1219f86`): retail returns at
`gUpdatePropTick.c:171` before the scheduler step (`:172`) and before all steering, and the port
suppresses both halves in `SpawnedCsacUnit.StepRetailMover`.

## Evidence

- `tests/FutureCop.Assets.Tests/LinkedTurretTrackingTests.cs:378`
  `LinkedTurretWithGunModelIdZero_SchedulerDoesNotStepAndTurretDoesNotSteer` asserts the scheduler
  half hard (`Assert.Null(linked.Slot.Target18)`) but its steering assertions are vacuous: the
  synthetic record runs with `PropFlags` `0x19` (fixed-target mode), and with no target the tick
  falls back to the authored heading, so it changes nothing either way.
- Independent review of PR #37 at `87ddbeb`: mutation "guard on the scheduler only, tick still
  runs" survived the suite; mutation "guard removed entirely" failed at
  `LinkedTurretTrackingTests.cs:418`.
- The doc comment at `src/FutureCop.Game/LinkedTurretPlacement.cs:229-246` claims the guard stops
  the turret from steering off the authored heading. That statement is only proven for the
  acquisition path, not for the tick itself.
- Retail basis: `gUpdatePropTick.c:170` dispatches the `+0xC` queue, `:171` returns when
  `self->model` is null, `:172` steps the scheduler (`asm 0x8002CC84-0x8002CC94`), and the steering
  and matrix work follow.

## Task

Close the coverage gap without touching the production guard:

- Add a second regression in which the missing gun model is the only thing that stops visible
  movement — a record in spin mode (`tACT` bit 8) or one whose mode-search steering would move the
  turret on the first frame. Drive it through `LevelScene.AdvanceSoloFrame` like the existing test,
  and assert the pose and basis are unchanged over the frame budget.
- Show the red proof: with only the tick half of the guard removed, the new test must fail; with the
  guard intact it passes.
- Correct the doc comment at `LinkedTurretPlacement.cs:229-246` so it states what is actually
  proven. Do not weaken the existing regression.

## Parity audit

- **.NET vs PS1 — guard present, test incomplete.** `CsacUnitSpawner.cs:340-357` runs neither attack nor steering when `GunModel` is null, matching `gUpdatePropTick.c:170-173`. The existing fixed-target fixture checks acquisition but does not make the skipped steering observable.
- **Resolution.** Keep production behaviour. Add a spin-mode fixture and use the same record with a model as a positive control; update the comment once both halves are proved.
- **Reuse.** `LinkedTurretTrackingTests.LinkedTurretWithGunModelIdZero_SchedulerDoesNotStepAndTurretDoesNotSteer` still guards scheduler acquisition. No existing C vector was found for this split guard; the C early return is the contract.
- **New tests.** From `AdvanceSoloFrame`, compare authored yaw/basis before and after the frame. Pin the nonzero change in the positive control and require the new test to fail when only `linked.Tick(dt)` is moved outside the guard.

## Acceptance

- A mutation that disables only the tick half of the guard turns the new test red; the mutation is
  shown in the task report with the failing assertion line, and the source is restored
  byte-identically.
- `FC_REQUIRE_RETAIL=1 dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` is
  green with the new test counted, no skips.
- The doc comment makes no claim the tests do not cover.
