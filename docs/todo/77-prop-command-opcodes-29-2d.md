## Status

DONE for the command opcodes. The `0x29..0x2D` handler and its flag-0x04 early return run on both
prop ticks - the type-8 linked turret and the type-6 `Cact`/`Csac` linked prop that the four
shipped sends actually address - with the reachability audit closed (see `## Open`) and
`LevelScene.AdvanceSoloFrame` regressions on both receivers. The remaining `## Open` bullets are
linked-prop kind gaps (base entity, kind 30 references, `0x3E`), not gaps of this todo.

## Problem

The port has no consumer for the `+0xC` command opcodes `0x29..0x2D` that retail's
`func_8002CB20` (`gDispatchModelVariantCommands.c`) applies to a type-8 prop. A shipped or edited
scene that writes those opcodes therefore changes nothing in the port, while retail changes the
prop's kind/mode and can end the prop tick early.

## Evidence

- (Historical, before the deliveries below.) `src/FutureCop.Game/LinkedTurretPlacement.cs:242-246`
  recorded the gap in a doc comment: opcodes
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

Third delivery on `task/eight-1208-77` (type 6, the shipped receiver):

- **Reachability decode (shipped data, this delivery).** The RPNS pool of every mission on the disc
  (PA CONFT/HK/JOKE/OVMP/SLIM, CW FE/LAX1/LAX2/M1A1/M2C/M3A/M3B/M4A1/OV/UN) was disassembled with a
  symbolic operand stack, both from every record script start (header +0x24/+0x28/+0x2C) and from
  every pool offset, resolving ops 56/57/58 (tag/group/team) through the record id, the tACT +0x1D
  group byte and the +0x1C team byte. Exactly four sends carry an opcode of 0x29..0x2D, all 0x2D,
  all with immediate operands (no `arg1`, variable or pointer-bank operand feeds any of them, and
  no op 58 send exists for them): M3B pool 0x1f8 `B7 AD 81 38` (tag 55, arg 1; script 0x1f3 of
  Cact record 172, type 95) and 0x315 `B7 AD 80 38` (tag 55, arg 0; script 0x30d of record 213,
  type 95); M4A1 pool 0x14f `82 A3 AD 80 38` (`const+` 163, tag 163, arg 0; script 0x142 of
  record 307, type 95) and 0x57d `A0 AD 80 39` (group 32, arg 0; script 1 = 0x577 of the Csac
  type-20 record 399, which is itself in group 32). Receivers: M3B 55 (type 6), M4A1 163 (type 6),
  group 32 = M4A1 396 and 421 (type 6) and 399 (type 20). No type-8 record is addressed. All four
  type-6 records are Cact actors (gLoadActorChunk) and carry tACT +0x40 = 0x04 (163: 0x14) with
  mode 0 (55, 163: the yaw + 0x800 turn) or mode 1 / kind 1 (396, 421: the player-class search),
  so the flag stops a visible turn on every one of them.
- **Type-20 verdict (from C).** `gHandleMountedTurretCarrierMessages` (func_800395A8) routes
  message 6 to func_800382B4 (gHandleType5Entity) and the +0x158 child sync; its only walk of the
  +0x0C slots removes opcodes 0x32..0x34 while unk15A == 1 (gHandleType5Entity.c:266-278) and never
  calls func_8002CB20 - gUpdatePropTick.c is the sole caller in the source tree. So record 399 does
  not consume 0x29..0x2D; retail leaves the pair queued, exactly as the port's spawned type-20 unit
  does. No carrier change was needed.
- **Type-6 init and tick** (`LinkedPropPlacement.cs`): the kind-6 branch of gInitObjectFromDef
  (func_8002C584) - no child (+0x100/+0x104 cleared, :297-299), +0xDF from st+0x40 bits 0/1/4/8/
  0x10/0x20, the heading matrix with +0xEC = +0xF2 = st+0x38 and +0xF4 = 0, the steering fields
  (+0xE8 = (st+0x3C * 16 / 218) >> 4, +0xEA, +0xDE, +0xDC) for bits 4 or 1, +0xF0 = st+0x38 for
  bit 8, the ground placement without a child (+0x54 = gQuerySurfaceHeight(+0x50, rank of st+0x34)
  + (st+0x3A << 4), :387-391), the unconditional attack slot (:393) and the frame vertex in +0x5C
  (:395-397). `SpawnedCsacUnit.LinkedProp` carries it; `StepRetailMover` runs the gUpdatePropTick
  order of the type-8 path - queue dispatch (:170), +0x28 model guard (:171), scheduler step
  (:172), the flag-0x04 early return and steering (:173-291) - and then the animation step of
  :293-296 (`gAdvanceAnimTrack(self, anim, dt, 0)` while the model has a clip table), which the
  type-8 twin still lacks. `FillBasis`, `SyncAttackOwner`, `StepArmyAttack`,
  `ArmLinkedPropAttack` and the spawn placement of `CsacUnitSpawner` handle the kind-6 prop like
  the turret; the angle helpers of `LinkedTurretPlacement` (`StepAngle`, `PitchTowards`,
  `ReadDescriptor`) are shared.
- Regressions (`LinkedPropPlacementTests`, 4 tests through `LevelScene.AdvanceSoloFrame`):
  `ShippedM3BRecord55_Type6Prop_...` loads the shipped CW/M3B.MIS scene, spawns the shipped record
  55 through the spawner and lets the mission's own scripts deliver the shipped stop send (captured
  as (55, 0x2D, 0) through the scene VM) before the shipped resume and stop bytes are executed
  from the mission pool; `ConftType6Prop_Flag04Command_...` (fixed target, the scheduler acquires
  under the flag, the animation still advances, argument 1 resumes), `ShippedM4A1GroupSend_...`
  (the shipped group-32 bytes freeze a searching group-32 prop and skip a group-7 twin) and
  `ConftType6PropWithoutModel_ConsumesVariantCommandsBeforeTheModelGuard_...` (harness vectors).
  Mutations on the 18 turret + prop tests: dispatch call removed (4 failures), flag-0x04 return
  removed (3), dispatch moved behind the model guard (1), animation step removed (1), mode-0 turn
  removed (1), scheduler step removed (1), 0x2D polarity swapped (4), ground placement replaced by
  the record y (2), steering divisor 300 (2), steering gate without bit 4 (2); the rank mapping
  mutation survives (ranks -1 and -2 return the same height at record 55's position).

Fourth delivery on `task/eight-1208-77-agy` (`Cact` type-6 scene-load path):

- **`CactLinkedPropLoader` & `CactLinkedPropEntity` (`src/FutureCop.Game/CactLinkedPropLoader.cs`).**
  Ports the `Cact` type-6 actor path of `gLoadActorChunk` (`8004D6D4.c:145-164` ->
  `gSpawnQueuedEntityAndGetId` `8004D4D4.c`): `LevelScene.EnableObjectives` spawns every qualifying
  `Cact` type-6 record into `EntityWorld` (`D_8009FA40`) in archive order (without creating a
  synthetic `Csac` slot/timer and without `SpawnedUnitFlag`), queues/applies map occupancy in
  `MapObjectRegistry` before `FinishLevelLoad` (with `LiveEntityPosition` returning `(c.X, c.Y, c.Z)`),
  registers ground objects when `tACT +0x40 & 0x10` is set, and arms the attack owner in `_armyWorld`.
- **Shared tick & command routing.** `LinkedPropPlacement.StepMessage6`, `CreateAttackOwner`, and
  `SyncAttackOwner` are shared between `SpawnedCsacUnit` and `CactLinkedPropEntity`.
  `PurchasePadSystem` routes op 56 (tag) and op 57 (group) sends to `IEntityCommandTarget` (`SpawnedCsacUnit`
  and `CactLinkedPropEntity`), and `LevelScene`'s op 58 (team) handler includes `CactLinkedPropEntity`.
- **Regressions (`LinkedPropPlacementTests`, 6 prop + 14 turret = 20 focused tests passing):**
  - `ShippedM3BRecord55_CactLoad_RegistersAtSceneLoadAndSteersUnderShippedRpnsSends` boots real
    `CW/M3B.MIS` (`EnableMechMovement` + `EnableFiring`) with no `Csac` mutation or manual spawn,
    verifies `Cact` type-6 record 55 in `EntityWorld`, observes shipped zone-213 stop (`0x30d` / pool `0x315`)
    and zone-172 resume (`0x1f3` / pool `0x1f8`) sends through `AdvanceSoloFrame`, and re-tests pool `0x315`.
  - `ShippedM4A1Group32_CactLoad_Reaches396And421AndLeavesType20_399Unaffected` boots real
    `CW/M4A1.MIS` (`EnableFiring`), verifies all 35 `Cact` type-6 records load in archive order (including
    group-32 396/421 and ground-flagged 163), lets zone 409 burst-spawn `Csac` type-20 399, verifies 396/421
    search-steer and then freeze on the shipped group-32 send (pool `0x57d`) while non-group-32 163 is
    untouched and live type-20 399 keeps `(0x2D, 0)` unconsumed in its `CommandQueue`, and exercises 399's
    retire script `0x577`.
- **Mutations killed on the 20 focused tests:** loader call removed in `LevelScene.cs` (2 failures),
  `DispatchModelVariantCommands` bypassed in `StepMessage6` (6 failures), flag-`0x04` early return
  bypassed in `Tick` (5 failures), `Tick` bypassed in `StepMessage6` (5 failures), `PurchasePadSystem`
  `IEntityCommandTarget` routing restricted back to `SpawnedCsacUnit` (2 failures).

Fifth delivery on `task/eight-1208-77-cact` (the remaining linked-prop kinds, their draw and muzzle):

- **Kinds 8/30/33/36 load.** `gGetEntityHandlerForType.c:64-69` routes kinds 6, 8, 30, 33 and 36 to
  `gHandleLinkedPropEntity`, and `gLoadActorChunk` (`8004D6D4.c:145-164`) spawns every `Cact` record
  of those kinds, so `CactLinkedPropLoader` now loads them all (`CactLinkedPropEntity.EntityTypes`).
  `LinkedPropPlacement.Create` runs the per-kind child branch of `gInitObjectFromDef`: kinds 8/33/36
  spawn the type-11 base at `obj +0x104` (`:280-299`) and the parent's origin is that base's frame
  vertex 0 under its instance matrix (`:385-386`; base placed by `gInitType11Entity.c:139-180` - the
  ranked surface plus the lift with the tACT +0x46 heading, the yaw-only branch for tACT +0x44 bit 0
  clear), carried as `BaseModel`/`BasePose` exactly like the Csac type-8 twin
  (`LinkedTurretPlacement.LinkedBasePoses`, extracted from `Create` without behaviour change); kinds
  6 and 30 spawn no child and keep the ground placement (`:387-391`); kind 30 also clears +0x100 and
  inits four model references at +0x108 (`:337-353`, not read by any ported code); kind 36 sets entity
  flag bit 0 (`:335`). Shipped census of the Cact linked-prop records on the disc: M4A1 31 type 8
  (Cobj 29 on base 30, key 6 with slot flag 0x100), M3B 22 type 30, M1A1 8 type 33 (Cobj 50 on base
  51, tACT +0x40 = 0x08) plus 33 type 8, M2C 9 type 8 / 3 type 30, M3A 45 type 8 / 5 type 30, LAX1
  4 type 8 / 15 type 30, LAX2 13 type 8 / 1 type 30; no shipped mission carries a type 36.
- **Unit-pass draw.** `LevelScene.Render` walks the `CactLinkedPropEntity`s of `EntityWorld` after
  the Csac units: the parent's `obj +0x28` model at its live +0x2C matrix with the tracked frame and,
  for the kinds that spawn one, the type-11 base model at `BasePose`. The face count is
  `LevelScene.CactLinkedPropPrimitives`, kept apart from `SpawnedUnitPrimitives` (unchanged,
  Csac units only).
- **Muzzle.** The army world's `func_80017668` binding (`8005F6E8.c:191`) resolves the slot owner
  through `LevelScene.ArmySlotPartVertex`: the `SpawnedCsacUnit` bindings (army, linked turret and
  linked prop slots) as before, plus the `Cact` prop armed against `_armyWorld`, whose part vertex
  is `UnitPartVertex(CactLinkedPropEntity)` over `Placement.Pose`; a slot without a live owner keeps
  the actor-position fallback. `LevelEnemyFire` steps and drains `_armyWorld` (its `World` is only the
  no-army fallback), so the Cact prop's direct-shot request carries the model part vertex.
- **Regressions (`LinkedPropPlacementTests`, 9 prop + 14 turret = 23 focused):**
  `ShippedM4A1Record131_Type8CactLoad_SpawnsItsType11Base_AndTheUnitPassDrawsBothModels` (base pose
  = rank -1 surface + 1925 << 4 at the record x/z with identity heading; parent origin = the base's
  part-0 vertex under that pose; `CactLinkedPropPrimitives` drops on retire by exactly the base's +
  the gun's accepted faces, each measured through the scene's own `QueueModel`/`PlacedMatrix`),
  `ShippedM3BRecord97_Type30CactLoad_HasNoChildOrSteering_AndIsDrawnAtItsGroundPoint` (no child,
  +0xDF 0, a frame beside the walker leaves the pose, the gun's faces drop by its exact count) and
  `ShippedM4A1Record43_FiringType6CactProp_MuzzleIsItsModelPartVertex_NotTheActorPosition` (key 1,
  slot flags 0x02, class 1: the production scheduler acquires the walker and every
  `ArmyShots` request of the slot carries the exact part-vertex coordinates, none the actor origin).
  The M4A1 archive-order assertion of the fourth delivery now covers every linked-prop kind.
- **Mutations killed on the 23 focused tests:** unit pass skips the base (1), unit pass skips the
  parent model (2), `ArmySlotPartVertex` ignores `Cact` props (1), `UnitPartVertex(CactLinkedPropEntity)`
  falls back to the actor origin (1), loader restricted to kind 6 (2), parent origin replaced by the
  record's ground point (1).

Sixth delivery on `task/eight-1208-77-queue` (shared `+0xC` queue for `func_8005FFB8` on linked props):

- **C opcode audit (`gApplyAttackCommands.c:61-109`, `asm/us/main.s:93334-93421`).**
  `func_8005FFB8` walks up to four `{op, arg}` slots at `obj +0x0C` (`while (i < 4)` at `:73`),
  stopping on `op == 0` (`:75-77`):
  - `0x1E`: `arg == 0` sets `obj->flags |= 0x100`, non-zero clears `0x100` (`:88-94`); consumes via
    `func_8002A5B4` (`:107`).
  - `0x1F..0x23`: writes `obj->unk06 = op - 0x1E` (`1..5`) and `obj->unk08 = arg` (`:80-87`); consumes
    (`:107`).
  - `0x26`: looks up `func_8005FF70(arg)`; when `idx >= 0`, writes `obj->entry = &D_800A2300[idx]`
    and `obj->unk20 = obj->entry->unk02` (`:95-101`); always consumes (`:107`).
  - `0x24`, `0x25` and `0x3E`: not in `func_8005FFB8` (`slti $v0, $v1, 0x24` then `beq $v1, 0x26`
    at `main.s:93352-93367`); hit `default: p += 2; i++; continue;` (`:102-105`), leaving them
    queued without stopping the walk. `0x3E` is instead handled upstream by `func_8004CECC`
    (`gDispatchQueuedEntityCommands.c:111-113`, `entity->unk23 = arg`, consumed at `:212` before
    message 6).
- **Explicit shared queue (`EntityCommandQueue.cs`, `EnemyEntities.cs`, `PurchasePadSystem.cs`,
  `LinkedPropPlacement.cs`).** `EntityCommandQueue` moves to its own file (`RawOps`/`RawArgs`);
  `AttackCommandQueue` wraps `EntityCommandQueue` (`SharedQueue`) and `EnemyEntity.BindCommandQueue`
  binds the attack owner's `+0x0C` view to the host entity's queue. `LinkedPropPlacement.StepMessage6`
  calls `attackOwner.BindCommandQueue(commands)` before `DispatchModelVariantCommands`
  (`gUpdatePropTick.c:170`), preserving `:170` -> `:171` (`Model` null guard) -> `:172`
  (`gStepAttackScheduler.c:165-167` -> `func_8005FFB8`) -> `:173-291` (`Tick`) -> `:293-296`
  (`Animation`).
- **Regressions (`SchedulerCommandQueueTests` + updated `LinkedPropPlacementTests.ShippedM4A1Group32...`
  through `LevelScene.AdvanceSoloFrame`):**
  - `ShippedM4A1_Scripts0x21aAnd0x577_ClearAndSetAttackDisableBitAndFiringThroughAdvanceSoloFrame`:
    zone 409's `0x21a` sends `(421, 0x1E, 1)`, clearing `Slot.Flags` bit `0x100` so prop 421
    acquires `scene.Actor.Id` and emits key-12 fire sounds (`ArmySounds`) while group-32 peer 396
    stays disabled (`0x100`); retiring `Csac` 399 runs `0x577` (`0x2D, 0` and `0x1E, 0`),
    restoring `0x100` on 421/396 and halting 421's timeline and firing. `ShippedM4A1Group32...`
    now asserts `(0x1E, 1)` and `(0x1E, 0)` consumption and `Slot.Flags & 0x100` instead of the
    pre-delivery "0x1E stays queued" gap.
  - `ShippedM3B_Script0x1f3_LeavesForeign0x51InSharedQueueAndConsumesTrailingAttackOpcodes`:
    zone 172's `0x1f3` delivers `(55, 0x2D, 1)` and `(55, 0x3E, 0)`; `(0x3E, 0)` stays intact at
    slot 0 across `func_8002CB20` and `func_8005FFB8` without mutating `Slot`, and trailing
    `0x26`/`0x22`/`0x1E` and `0x26`/`0x1F` opcodes behind it are consumed and enable direct-shot
    firing (`ArmyShots`).
  - `LinkedProp_VariantDispatchPrecedesModelGuard_SchedulerBehindGuard_And24_25StayQueued`:
    `Model == null` consumes `0x2D` (`:170`) and leaves `0x1E` queued (`:171`); `Model != null`
    leaves `0x24`/`0x25` queued while consuming unknown-key `0x26` without mutating `Slot`.
- **Mutations killed on the 12 focused tests (`SchedulerCommandQueueTests` + `LinkedPropPlacementTests`):**
  bypass `BindCommandQueue` (4 failures), move scheduler outside `Model` guard (2), swallow `0x1E`
  in `DispatchModelVariantCommands` (4), skip `0x1E` in `ApplyCommands` (3), skip `0x1F..0x23`
  (1), skip `0x26` (2), halt instead of advance on unknown opcode in `ApplyCommands` (2).

Seventh delivery on `task/1209-77` (type-6 receiver: call sites recorded, reader regressions):

- **Receiver identity.** All four shipped `0x2D` sends land on `Cact` type-6 records (M3B tag 55,
  M4A1 tag 163, M4A1 group 32 = 396/421), which `gLoadActorChunk` (`8004D6D4.c:145-164`) spawns
  through `gHandleLinkedPropEntity` (message 2 `gInitObjectFromDef`, message 6 `gUpdatePropTick`).
  The port tick that owns such a record is `CactLinkedPropEntity.HandleMessage`
  (`src/FutureCop.Game/CactLinkedPropLoader.cs:191-197`, `LiveObjectRegistry.MessageFrameTick`) ->
  `LinkedPropPlacement.StepMessage6` (`src/FutureCop.Game/LinkedPropPlacement.cs:195-220`). That
  method already called the handler at base commit `3b62fe8`: it binds the shared `+0x0C` queue and
  calls `DispatchModelVariantCommands` at `:207-209` before the `+0x28` model guard (`:210`), then
  `gStepAttackScheduler` (`:215`, `gUpdatePropTick.c:172`), `Tick` (`:217`; the flag-`0x04` early
  return is `:263` = `:173`), the steering of `:181-291` and the animation step (`:219-220` =
  `:293-296`). The `Csac`-spawned type-6 twin runs the same method
  (`CsacUnitSpawner.cs:415-420`). No production code changed for this delivery; the call sites were
  the only gap in the record.
- **A type-6 record carries `+0xDC`/`+0xDE`.** `+0xDE` = `Mode`, `+0xDC` = `Kind`
  (`gDispatchModelVariantCommands.c:72-78`, asm 0x8002CB80/0x8002CB88), seeded from tACT
  `+0x35`/`+0x36` by `gInitObjectFromDef.c:357-404` for every record with `tACT +0x40` bit 4 or
  bit 1 (`LinkedPropPlacement.Create:98-105`). The type-6 readers are `gUpdatePropTick.c:188-192`
  (`Mode == 0` -> the `yaw + 0x800` turn, `LinkedPropPlacement.Tick:274`) and `:195` (`Mode`/`Kind`
  are the class pair of `gFindTargetEntity`, `FindPropTarget:324-329`). A `0x2D` send writes neither
  word: it sets/clears flag `0x04` of `+0xDF` (`gDispatchModelVariantCommands.c:79-85`), i.e. only
  the early return of `:173`, so the scheduler of `:172` and the animation of `:294-295` still run.
- **Regressions (`LinkedPropPlacementTests`, every frame through `LevelScene.AdvanceSoloFrame` on a
  `CactLinkedPropEntity` loaded by `CactLinkedPropLoader.LoadFromRecords` from a CONFT type-6
  record):**
  - `CactType6Prop_QueuedFlag04Command_KeepsSchedulerAndAnimationRunning`: the queued `(0x2D, 0)`
    sets `0x04`, the yaw/basis/vertex freeze, the animation track still advances by dt every frame,
    and the scheduler still acquires the walker (`Slot.Target18`/`TargetId` = `scene.Actor.Id`).
  - `CactType6Prop_QueuedModeOpcodes_WriteTheModeKindTheType6ReaderConsumes`: mode 0 / kind 0 seeds
    turn on the `yaw + 0x800` branch; `(0x29, 1)` then switches the same record to the
    player-class search (`Found` = `scene.Actor.Id`, timer reload 1500, yaw stepped to the `:210`
    bearing), and `0x2A..0x2C` store `op - 0x28` plus the argument and are consumed.
  - `CactType6Prop_ForeignOpcodeAheadOfTheStopSend_StaysQueued`: `(0x3E, 7)` stays at slot 0 across
    both the `:170` pass and the scheduler pass of `:172`, the `(0x2D, 0)` behind it is consumed and
    freezes the turn, `(0x2D, 1)` resumes it.
  - Mutations on `task/1209-77` (29 focused `LinkedPropPlacementTests` +
    `LinkedTurretTrackingTests` + `SchedulerCommandQueueTests` cases): the
    `DispatchModelVariantCommands` call removed from `StepMessage6` (12 failures, the three new ones
    included), the flag-`0x04` early return removed in `Tick` (7, two of the new ones; the mode/kind
    case stays green because it never sets the bit), the scheduler step removed from
    `StepMessage6` (4, including the flag case's acquisition), the animation step removed (2,
    including the flag case's `Elapsed`). `LinkedPropPlacement.cs` was restored byte for byte
    (`sha256sum` equal to `git show HEAD:src/FutureCop.Game/LinkedPropPlacement.cs`, empty
    `git status --porcelain` for it) and rebuilt between each mutant and the restore.

## Open

**Audit record (task/p77-opus; re-verified independently of the earlier decode).**

- Retail addresses read:
  - Handler: `func_8002CB20` (`gDispatchModelVariantCommands.c:65-95`; asm 0x8002CB20-0x8002CC0C,
    0x2E gate `unk16 == 0x1E` at 0x8002CBC4). C harness `leaf_fewmore_b_harness.c:131`, marker
    8002CB20.
  - Prop tick: `gUpdatePropTick.c:170` (dispatch, asm 0x8002CC58) before the model guard `:171`
    (0x8002CC60-68), the scheduler step `:172` (0x8002CC84-94), the flag-0x04 test `:173`
    (0x8002CC9C) and the animation step `:293-296`.
  - Queue producers: the five `jal func_8004DA84` sites - 0x8004DC04 (`func_8004DB74` retry),
    0x8004DD30 (tag `func_8004DC64`), 0x8004DDBC (group `func_8004DD68`), 0x8004DE48 (team
    `func_8004DDF4`) and 0x8006A410 (script VM `func_80069D68`). No `%hi/%lo` reference to
    `func_8004DA84` exists. Receiver keys are copied from tACT by `func_8002A5F4`
    (`gInitEntityBase.c:119-122`).
- Readers:
  - `+0xDE` (mode): `gUpdatePropTick.c:188` (mode 0 turns to yaw + 0x800) and `:195` (class
    selector of `gFindTargetEntity`).
  - `+0xDC` (kind): `:195` (class value).
  - Flag `0x04` at `+0xDF`: `:173`, which skips the spin and steering blocks only. The scheduler
    (`:172`) and the animation (`:293-296`) still run.
  - The only other writers are the seeds `gInitObjectFromDef.c:357-404` (+0xDF bits, +0xDE/+0xDC
    from st +0x35/+0x36).
- Shipped-data search that decided reachability:
  - Scope: a scratch symbolic decoder (not committed) over every RPNS pool and every Cfun tEXT
    blob of the 15 shipped MIS files.
  - Semantics: `gInterpretEntityScript.c:179-411`. Sends are op 56 (c == 0 self, else tag), 57
    (group) and 58 (team).
  - Starts: every record script word (header +0x24/+0x28/+0x2C, with the owner bound for self
    sends) and every post-NUL offset, with a fork at op 20.
  - Superset check: a brute-force decode from every byte of every file.
  - Result: the only in-range sends are four `0x2D` sends with immediate operands. No send has a
    computed opcode, and there is no self send or op-58 send in range. Sites (op byte):
    - M3B pool 0x1fb (tag 55, arg 1, script of Cact 172);
    - M3B pool 0x318 (tag 55, arg 0, script of Cact 213);
    - M4A1 pool 0x153 (tag 163, arg 0, script of Cact 307);
    - M4A1 pool 0x580 (group 32, arg 0).
  - Inline header load scripts: no brute-force hit lies inside a SHOC/SHDR request header.
  - Receivers: M3B tag 55 = Cact type 6 (M3B carries no type-8 record). M4A1 tag 163 = Cact type
    6. M4A1 group 32 = Cact 396/421 (type 6) and Csac 399 (type 20). The 31 M4A1 type-8 records
    have groups {2, 3, 4, 5, 6, 61} and none has id 163.
  - Verdict: **no shipped send reaches a type-8 prop.** The shipped sends reach the type-6 twin,
    which runs the same `gUpdatePropTick`, so the handler is live gameplay there. Type 20 does not
    call `func_8002CB20`.
  - The type-8 handler stays: it is the same C function on the same tick, not code added for the
    todo.
- Regressions through `LevelScene.AdvanceSoloFrame`: see `## Implementation`. The mutations
  re-run on task/p77-opus are recorded in the delivering commit message.

**Superseded by the seventh delivery on `task/1209-77`** (this file's earlier reading of the gap):

- The type-6 receiver is **not** an open item and never lacked a call site at base commit
  `3b62fe8`: `LinkedPropPlacement.StepMessage6` ran `DispatchModelVariantCommands` before the
  `+0x28` model guard already, so the third/fourth deliveries' wiring is what the seventh delivery
  pins with regressions (`CactLinkedPropLoader.cs:191-197` ->
  `LinkedPropPlacement.cs:195-220`). Anything above that still describes the type-6 tick as
  unported predates those deliveries; the reader list and the shipped-data search of this record
  stand unchanged and were re-confirmed (a type-6 record does carry `+0xDC`/`+0xDE`, seeded by
  `gInitObjectFromDef.c:357-404`, read at `gUpdatePropTick.c:188-192` and `:195`).

**Still open:**

- The kinds 8/33/36 type-11 base is a pose on the `CactLinkedPropEntity`, not the second live entity
  retail spawns at `obj +0x104` (`gInitObjectFromDef.c:280-299`): the child's own message traffic
  (`gHandleLinkedPropEntity` messages 4/9/11/14 syncing flags, bit `0x2000000` and `+0x1C` to it, and
  the `obj +0xB4` back-link) has no port counterpart, and the base is never targetable or hittable on
  its own. Its slope branch (tACT +0x44 bit 0 -> `gGetGroundHeight` + `gBuildBasisFromPair`,
  `gInitType11Entity.c:160-168`): delivered by todo 231 (PR #67).
  Reviewer notes (PR #67), both still open: retail's list order is base, child, parent -
  `gSpawnQueuedEntity` assigns id N to the parent, runs the init that spawns the base (N+1) and the
  kind-33 child (N+2), and appends the parent only afterwards (`gSpawnQueuedEntity.c:57-59`,
  `gInitObjectFromDef.c:285-318`) - while the port appends the parent first and gives its kind-33
  child N+1 (`CactLinkedPropLoader.RegisterLinkedEntity`), with the base still a pose. And
  `LinkedPropPlacement.Create` falls back to the part-0 index when the part-1 index is out of range,
  while `gTransformPartVertex` indexes `model->parts[part]` unchecked (`gTransformPartVertex.c:86`);
  retail has no fallback.
- Kind 33's second child: delivered by todo 235 (PR #67).
- Kind 36's capture fields (`+0xF6..+0xFE` from `st+0x48`, `:326-335`) and the
  `gTryCaptureObjective` path (`func_8002D1A0`, message 10 for kind 0x24) are not ported; no shipped
  mission carries a type 36, so nothing exercises them.
- Kind 30's four model references at `obj +0x108` (`gInitObjectFromDef.c:337-353`, from the def's
  aRSL list) are not carried: no ported reader consumes them.
- The whole entry pass of `func_8004CECC` and the tag/group/team pair the sends store in every live
  entity's `+0x0C` slots: delivered by todo 229 (PR #67). `SpawnedCsacUnit` paths outside
  `LinkedPropPlacement.StepMessage6` (the `Csac` type-8 `LinkedTurret` and mobile types 5/9/28 in
  `CsacUnitSpawner.cs`) still do not bind `_attackOwner.Queue` to `CommandQueue`.
- The spin block (`:174-180`, flag 2): delivered by todo 232 (PR #67). Still open: the animation step
  at `:293-296` for the type-8 turret, which also runs under flag `0x04`, has no linked-gun
  counterpart in the port.
- The spin (:178) and the steering (:288) re-transform the frame vertex of animation frame 0
  (`_frameX`/`_frameY`/`_frameZ`, taken from `FrameBounds[0]` at create time), while C transforms
  `&self->model->frames->frame[self->frame]`, the current frame (`gUpdatePropTick.c:178,288`; port
  `LinkedPropPlacement.Tick` and `LinkedTurretPlacement.Tick`).
- The port carries no `obj +0x68` radius for the prop or its candidates, so the `:206` limit compares
  the plain vector length.
