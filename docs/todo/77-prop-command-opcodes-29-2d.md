IN_PROGRESS (task/1205-77)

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

## Implementation

Partial delivery on `task/1205-77` (type-8 linked prop only; type 6 stays open below):

- `LinkedTurretPlacement.DispatchModelVariantCommands` ports func_8002CB20 for the queue walk the C
  harness pins (`leaf_fewmore_b_harness.c:131-171`): op 0 ends, 0x29..0x2C write `Mode` (+0xDE =
  op - 0x28) and `Kind` (+0xDC = zero-extended argument), 0x2D sets/clears `PropFlags` bit 0x04,
  0x2E is consumed without a rebind (unk16 of a type-8 gun is 8, not 0x1E, asm 0x8002CBC4), unknown
  opcodes stay queued, consumed slots are compacted without advancing the index (func_8002A5B4).
- `Create` seeds `Mode`/`Kind` from tACT +0x35/+0x36 like gInitObjectFromDef.c:377-378 (the shipped
  CONFT record 18 carries mode seed 4).
- `SpawnedCsacUnit.StepRetailMover` runs the dispatch before the `GunModel` null guard
  (gUpdatePropTick.c:170 before :171); `PurchasePadSystem.SendEntityCommand` binds the unit's
  `CommandQueue` to the obj +0x0C slots it fills.
- `LinkedTurretPlacement.Tick` returns early on `PropFlags & 4` after the caller's scheduler step
  (:173) and reads `Mode == 0` for the yaw + 0x800 turn of :188-191 (flag 1 without flag 0x10).

Readers: `+0xDE` is read at :188 (ported) and is the class selector of the prop's own gFindTargetEntity
search at :195; `+0xDC` is that search's class value. Both are ported now (second delivery below).

Regressions (`LinkedTurretTrackingTests`, all through `LevelScene.AdvanceSoloFrame` and
`PurchasePadSystem.SendEntityCommand`): `ConftType8Turret_Flag04Command_...` (bit set, scheduler
still acquires, yaw/basis/vertex frozen, argument 1 resumes), `ConftType8Turret_ModeOpcode_...`
(theory 0x29..0x2C: seeds, mode/kind write, leaving the mode-0 turn back to the heading) and
`LinkedTurretWithGunModelIdZero_ConsumesVariantCommandsBeforeTheModelGuard_...` (C-harness queue
vectors: foreign opcode stays, compaction, 0x2E no-op, four foreign opcodes intact). Mutations
killed: handler call removed (6 failures), early return removed (1), mode-0 branch disabled (4),
dispatch moved behind the gun guard (1).

Second delivery on `task/1205-77` (routing and the prop search):

- **Tag/group routing.** `PurchasePadSystem` wires RPNS op 57 (`OnCommandByGroup`) for the first time
  and extends its op 56 walk: every kind other than the three tag bypasses and the two pad kinds
  (0x7A/0x3D) now goes to `gSendEntityCommand` for the addressed entity
  (`EntityCommandDispatch.SendCommandByGroup`, `gSendCommandByGroup.c:42-46`, group byte +0x17 =
  tACT +0x1D per `gInitEntityBase.c:120`; tag walk `gSendCommandByTag.c:58-62`). The port binds
  obj +0x0C only for `SpawnedCsacUnit`, so only spawned units receive these kinds; the other entity
  classes keep their kind-specific handlers. `AcceptsEntityCommand` (type filter of
  `8004DA84.c:49-62`) applies unchanged.
- **Prop search.** `LinkedTurretPlacement` gains `Range` (+0xEA, tACT +0x3E,
  `gInitObjectFromDef.c:373`), `Timer` (+0xF0, :375), `Found`/`FoundId` (+0xE0/+0xE4, :376) and the
  branch of `gUpdatePropTick.c:193-208`: timer -= dt, on expiry
  `gFindTargetEntity(self, mode, kind, 1, range << 4, 0xffff0000, 0)` through the port's
  `EnemyAttackScheduler.FindTargetEntity` over the unit's attack-world block, reload 1500, then the
  id validation (:200) and the `gVectorLength3D(delta) < range << 4` limit (:206) before the shared
  yaw/pitch derivation (:210-249). The port carries no obj +0x68 radius, so the radii of :206 are 0.
  Earlier entries of this file named the pair +0xE8/+0xEC and the timer +0xEE; the struct at
  `gUpdatePropTick.c:19-23` and `gInitObjectFromDef.c:373-376` give +0xEA/+0xE0/+0xE4/+0xF0.
- Regressions: `ConftType8Turret_TagAndGroupSends_ReachTheSpawnedUnitsQueue_AndTheTickConsumesThem`
  (RPNS bytecode ops 56/57 through the scene's VM state: tag send sets flag 0x04, a non-matching
  tag and group store nothing, the group send clears it again) and
  `ConftType8Turret_SearchOpcode_RunsThePropTargetSearch_AndTracksTheFoundTarget` (mode 0 never
  searches; the tag send of 0x29/1 makes the tick find the player walker, reload 1500, steer at
  its bearing; out-of-range and stale-id fallbacks). Mutations killed on the turret suites (16
  tests): tag branch removed (2), group walk removed (1), search removed (1), range test removed
  (1), id validation removed (1), timer reload removed (1), mode-0 branch disabled (5).

## Open

- **Type 6 (the shipped receiver) is not ported - unbuildable without a type-6 prop tick.** The four
  shipped 0x2D sends reach type-6 records (reachability audit above). Retail ticks them through
  `gHandleLinkedPropEntity` (`gGetEntityHandlerForType.c:64-69` maps types 6/8/30/33/36 to it) and
  so through `gUpdatePropTick.c:170-173`, but the port has no type-6 object at all:
  `LinkedTurretPlacement.Create` returns null for every type but 8 (its first guard), and no other
  port code handles type 6. The tag/group sends now reach a spawned type-6 unit's queue if one is
  spawned, but nothing consumes it; building the type-6 tick needs its own init path
  (`gInitObjectFromDef.c` kinds 6 and the message-2 setup of func_8002C584) first. Not attempted
  here to avoid inventing it.
- The shipped M4A1 group-32 send also addresses the type-20 Csac record 399. Its spawned unit now
  receives the pair in obj +0x0C, but the port has no type-20 consumer
  (`gHandleMountedTurretCarrierMessages`, func_800395A8), so the pair stays queued there as well.
- Only spawned Csac units receive tag/group sends of kinds without a port handler; markers,
  elevators, pads and the players keep their kind-specific routes.
- The spin block (:174-180, flag 2) and the animation step at :293-296, which also runs under flag
  0x04, have no linked-gun counterpart in the port.
- The port carries no obj +0x68 radius for the prop or its candidates, so the :206 limit compares
  the plain vector length.
