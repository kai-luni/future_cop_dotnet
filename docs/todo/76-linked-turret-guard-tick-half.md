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

## Acceptance

- A mutation that disables only the tick half of the guard turns the new test red; the mutation is
  shown in the task report with the failing assertion line, and the source is restored
  byte-identically.
- `FC_REQUIRE_RETAIL=1 dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` is
  green with the new test counted, no skips.
- The doc comment makes no claim the tests do not cover.

## Open

- The isolated tick test places a target pair in the slot and detects the tick-only mutation. The
  scene test with real enemy fire detects the scheduler mutation but stays green on the tick-only
  mutation: the disabled scheduler is the only writer of that slot's target pair.
- The checked retail type-8 records do not supply a gunless spin or mode-search fixture, and no
  production path was found that removes the gun model after acquisition. Do not treat either
  test as covering this combination through the real firing path.
- The linked turret, army handler, and Sky Captain own different attack slots. The target bridge
  in `LevelEnemyFire.cs` writes `ArmyHandler?.Slot`, and the turret's `GunModel` is set at creation.
  Another real writer into the gunless turret's own slot, or a separately ported autonomous
  steering path, would be necessary to distinguish a tick-only mutation without fixture setup.
