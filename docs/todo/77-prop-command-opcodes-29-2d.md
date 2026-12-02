## Problem

The port has no consumer for the `+0xC` command opcodes `0x29..0x2D` that retail's
`func_8002CB20` (`gDispatchModelVariantCommands.c`) applies to a type-8 prop. A shipped or edited
scene that writes those opcodes therefore changes nothing in the port, while retail changes the
prop's kind/mode and can end the prop tick early.

## Evidence

- `src/FutureCop.Game/LinkedTurretPlacement.cs:242-246` records the gap in a doc comment: opcodes
  `0x29..0x2C` write kind/mode at `+0xDC`/`+0xDE`, opcode `0x2D` sets flag bit `0x04` at `+0xDF`.
- Retail dispatch site: `gUpdatePropTick.c:170` runs the queue before the `+0x28` model guard at
  `:171`; the handler is `gDispatchModelVariantCommands.c`.
- The port's only `+0xC` consumer is `EnemyAttackScheduler.ApplyCommands` (`8005FFB8.c`), which
  handles opcodes `0x1E..0x26` only. The `0x2E` model swap is out of scope: it applies only when
  `unk16 == 0x1E`, which a type-8 gun never is.
- No board entry existed for this gap; the finding came out of the PR #37 review at `87ddbeb`.

## Task

Audit, then port only what the original actually does:

- Read `gDispatchModelVariantCommands.c` and establish what `0x29..0x2D` write and which readers
  consume the fields afterwards (`+0xDC`, `+0xDE`, flag `0x04` at `+0xDF`).
- Determine from the shipped CONFT records and the mission command streams whether any type-8 prop
  actually issues those opcodes. Record the search forms and the result: a grep for the literal
  offset alone is not evidence.
- If the opcodes are reachable, implement the handler on the port's prop tick, including the early
  return for flag `0x04`, and cover both a field write and the early return with regressions driven
  through `LevelScene.AdvanceSoloFrame`. If they are provably unreachable for type 8, document that
  in the doc comment with the addresses checked instead of writing dead code.

## Parity audit

- **.NET vs PS1 — handler missing; retail mission reachability unproven.** `CsacUnitSpawner.cs:340-357` and `LinkedTurretPlacement.cs:240-284` have no equivalent to the queue consumer at `gUpdatePropTick.c:170`. `gDispatchModelVariantCommands.c:72-84` consumes the five opcodes; bit `0x04` skips steering after the scheduler, not the scheduler or final animation.
- **Resolution.** Decode RPNS instructions and operand sources rather than searching for raw `29`–`2D` bytes. Follow tag/team/type/indirect dispatch and nested scripts to live type-8 IDs; inspect direct C queue producers as well. If reached, consume variant commands without swallowing scheduler/foreign commands and preserve command-before-null-model ordering; otherwise document the verified data limitation rather than assuming it.
- **Reuse.** `leaf_fewmore_b_harness.c:131` (`8002CB20`) gives the changed fields, slot compaction and foreign-command controls. Reuse the production scene fixture from `LinkedTurretTrackingTests`.
- **New tests.** Drive a mode/type change and a steering-suppression command from the scene's queue in separate cases; assert scheduler and animation still run under the steering bit. Include a queue compaction/foreign-command case and a null-model command-consumption case if the path is implemented.

## Acceptance

- The `## Open` section of the delivered change names the retail addresses read, the readers of
  `+0xDC`/`+0xDE`/flag `0x04`, and the shipped-data search that decided reachability.
- If implemented: a regression fails when the opcode handler is removed and another fails when the
  flag-`0x04` early return is removed; both run through the production tick.
- The full retail suite is green with no skips and no weakened assertions.

## Open

The reader side is already established by a research pass on this head, so the audit does not have
to repeat it; only the reachability question remains:

- Writers: `gDispatchModelVariantCommands.c:72-78` for `0x29..0x2C`, `:79-84` for `0x2D`.
- Readers of the kind/mode bytes: the steering half of the prop tick only - `gUpdatePropTick.c:195`
  (`gFindTargetEntity(self, mode, type, ...)`) and the `mode == 0` "face backwards" branch at
  `:188`.
- Reader of flag `0x04`: `gUpdatePropTick.c:173`, which jumps to the end of the steering block. It
  is **after** the scheduler step at `:172` and does not stop the animation step at `:293-296`, so
  the flag ends the turret's aim tracking, not the whole tick. An earlier version of this entry
  said "before the scheduler steps"; that was wrong.
- No fire visual is gated on any of those fields: the muzzle transform
  (`gFireEntityWeapon.c:191`), the projectile spawn (`:414-416`), the secondary column
  (`:431-441`) and the fire sound (`:452`) read only the attack def and the slot.
- Reachability in shipped data is still open: no PA mission script examined so far queues a
  `+0xC` opcode in this range, but the search forms and the full opcode stream per mission have to
  be recorded in the delivering change before anything is called unreachable.
