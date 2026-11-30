## Problem

The port has no consumer for the `+0xC` command opcodes `0x29..0x2D` that retail's
`func_8002CB20` (`gDispatchModelVariantCommands.c`) applies to a type-8 prop. A shipped or edited
scene that writes those opcodes therefore changes nothing in the port, while retail changes the
prop's kind/mode and can end the prop tick early.

## Evidence

- `src/FutureCop.Game/LinkedTurretPlacement.cs:242-246` records the gap in a doc comment: opcodes
  `0x29..0x2C` write kind/mode at `+0xDC`/`+0xDE`, opcode `0x2D` sets flag bit `0x04` at `+0xDF`
  which makes `gUpdatePropTick.c:174` return before the scheduler steps.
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

## Acceptance

- The `## Open` section of the delivered change names the retail addresses read, the readers of
  `+0xDC`/`+0xDE`/flag `0x04`, and the shipped-data search that decided reachability.
- If implemented: a regression fails when the opcode handler is removed and another fails when the
  flag-`0x04` early return is removed; both run through the production tick.
- The full retail suite is green with no skips and no weakened assertions.
