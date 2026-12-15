## Problem

Todo 123 wired the four non-elevator ground-object registration sites and fixed the probe
radius, box base index and cull coupling. Two parity gaps outside that acceptance are still
open and would be lost by the deletion of 123. The first is **Latent** (no shipped record
reaches it); the second is reachable.

1. **Latent — the rail-mover registration site covers only Csac types 5/28.** Retail reaches
   `gInitRailMoverEntity` from Cact rail movers and from types 20/26 as well; the port registers
   only the Csac type-5/28 arm. No shipped record of types 5/20/26/28 carries the `0x4000`
   entity flag, and Cact type-5/20/26/28 records have no loader, so nothing exercises the gap.
2. **Type-12 placed-prop draw and damage.** The draw uses the scene-node window as a stand-in
   (no retail per-view entity grid or message-3 pass), and the base damage arms of these props
   are not ported. Reachable: 22 shipped CW type-12 records.

## Evidence

- **Rail mover (Latent).** C: `gInitRailMoverEntity.c:124-126` (`func_800378BC`) —
  `if (self->flags & 0x4000) gRegisterGroundObject(self, 0)`, gated on the `+0x24` entity flag
  word. Its caller `gHandleType5Entity` message 2 (`gHandleType5Entity.c:177`) is reached by
  type 5 directly, type 28 (`gInitType28Entity.c:53`), type 20
  (`gSetupMountedTurretCarrier.c:73`) and type 26 (`gSetupType26Entity.c:68`); a Cact type-5
  record reaches it through `gLoadActorChunk`'s default spawn →
  `gGetEntityHandlerForType(5)` (`gGetEntityHandlerForType.c:62-63`). Port:
  `CsacUnitSpawner.cs:1349-1351` registers only `TankEntityType` (`0x05`) /
  `HeavyTankEntityType` (`0x1C`) with `Flags & 0x4000`; `CactLinkedPropLoader.EntityTypes:208`
  is `{6,8,30,33,36}` and no Cact loader handles types 5/20/26/28. Shipped census (123): no
  type-5/20/26/28 record carries `0x4000` across every Cact and Csac record of every mission.
- **Type-12 draw and damage.** C: `gHandlePlacedPropMsg.c` — message 2 registers the ground
  object (`:86`, ported); the draw and the base damage arms are separate passes. Port: the
  placed prop is drawn through the scene-node window stand-in (`MapObjectRegistry.cs:725`
  builds the basis from `+0x24`/`+0x26`, `gHandlePlacedPropMsg.c:80`), with no retail per-view
  entity grid or message-3 pass, and the base damage arms are not ported (123 `## Open`).
  Reachable: 22 CW type-12 records (M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1; PA 0). Todo 184
  covers purchase-pad orientation, not this draw/damage gap.

## Task

- Wire the rail-mover registration for the Cact path and types 20/26 behind the same
  `flags & 0x4000` gate, mapping to `gInitRailMoverEntity.c:124-126`. Because no shipped record
  reaches it, record the search and use a clearly identified synthetic case; do not invent a
  shipped record. If Cact type-5/20/26/28 records need a loader first, scope that separately
  and report the plan rather than a cross-cutting change.
- Port the type-12 placed-prop draw against the retail per-view entity grid / message-3 pass
  and the base damage arms, reading the actual C before asserting behaviour. A symptom retail
  also shows is not a defect unless a distinct divergence is demonstrated.

## Acceptance

- The rail-mover change has a regression that fails when the registration call is removed,
  through the real loader/spawner; the synthetic case is identified and the negative shipped
  census is recorded.
- The type-12 draw/damage change has a production-path regression using shipped CW records,
  shown red without the fix and green after restore + rebuild; no existing assertion weakened.
- `GroundObjectQueryTests`, `ElevatorTests` and the full retail Assets suite (and Gpu if
  rendering is touched) stay green with no skips.

## Open

Verified delivered, resolved or unreachable on base `1873c7a` (dropped from the carry, recorded
so the knowledge survives the deletion of 123):

- **Csac linked-prop kinds 30/33/36 `unk40 & 0x10` gate — delivered.** The 123 claim "wired on
  the type-8 and type-6 arms only" is stale. `CsacUnitSpawner.cs:1333-1344` calls
  `LinkedPropPlacement.Create` with no kind filter; `Create` accepts kinds 6/8/30/33/36
  (`LinkedPropPlacement.cs:99-100`) and the arm registers on `unk40 & 0x10` at `:1342`. The
  arm's own comment (`:1331-1332`) names kinds 33/36. The C gate
  (`gInitObjectFromDef.c:399-401`) is kind-agnostic, so the port matches for every linked-prop
  kind. (The stale "Dispatch type 6" comment at `:1336` describes only one kind.)
- **Types 89/99 — resolved, never reach registration.** `gLoadActorChunk.c:136` dispatches
  resource type `0x59` → `gLoadActorDef59` (`func_800706C4`, `gLoadActorDef59.c:14`) and `:118`
  dispatches `0x63` → `gRegistryLoad` (`func_8006A918`, `gRegistryLoad.c:68`). Neither calls
  `gSpawnQueuedEntityAndGetId` / `gInitObjectFromDef` (the default entity spawn is at `:163`),
  and `gGetEntityHandlerForType.c:103-104` returns 0 for both types (`default:`). They carry
  `unk40 & 0x10` in their def blocks but never become registered ground objects.
- **Type 16 — unreachable, now provable.** The 123 claim "`gRotatingPropEntityHandler` is not
  decompiled" is stale: `gHandleRotatingPropMsg.c` and `gInitRotatingProp.c` exist. Message 2 →
  `gInitRotatingProp` (`func_8002FA20`) → `gEntityBaseHandler` (`gInitEntityBase`,
  `func_8002AD58`, `gInitRotatingProp.c:83`); other messages delegate to `gEntityBaseHandler`
  (`gHandleRotatingPropMsg.c:115`). None of the rotating-prop files calls
  `gRegisterGroundObject`, and `gInitEntityBase` is not one of its callers. Verified caller
  list: `gInitObjectFromDef`, `gInitMoverObject`, `gInitRailMoverEntity`, `gInitElevator`,
  `gHandlePlacedPropMsg` (`gStepElevator.c:87` only declares the symbol). Type 16 never
  registers a ground object.

## Status

Delivered on `task/1216-253` (base `641a717`); the Cact class-5 loader (open item 1) followed on
`task/1217-253` (base `0e53a8b`); the class-5 message-3 draw and the deterministic halves of the two
tails followed on `task/1218-253` (base `cf73510`). Still open: the type-26 lock range and mode clamp,
the type-28 mounted parts, five class-5 message arms, the type-20 ground registration (item 2) and the
base damage arms of a record without the ignore-hits bit - each with the reason it cannot be closed
here, under the last `## Open`.

- **Class-5 message-3 draw — implemented.** `LevelScene.Render` submits the `obj+0x28` model of every
  live `CactClassFiveEntity` at its `obj+0x2C` basis and `obj+0x50` position, with the frame
  `gSetModelFrame` commits on the tick (`800382B4.c:282-283`) and the `+0x92/+0x93` range bytes, and
  skips an entity whose `obj+0x24` carries `0x20` (`gEntityBaseHandler.c:83-87` ->
  `gSubmitModelWithUvOffset.c:58-69`). Counter `LevelScene.CactClassFivePrimitives`. Measured: 27 live
  class-5 records of `M2C.MIS` queue 117 faces, 0 once `0x20` is set on each of them.
  Regression `CactClassFiveResidualTests.ShippedCactClassFiveActors_AreDrawnAndRespectTheMessageThreeGate`.
- **Type-26 setup tail, descriptor bytes — implemented (data coverage).** `gSetupType26Entity.c:69-83`:
  `+0x15F = def->f48`, `+0x160 = def->f4F`, `+0x162 = 0`, `+0x163 = def->f49 | 1`, `+0x164 = def->f4A`,
  `+0x165 = def->f4B`, `+0x166 = def->f4C`, `+0x167 = def->f4E`, with `def` the spawn record at
  `s0 + 0x08` (`gLoadActorChunk.c:103,157-163`). Fields `CactClassFiveEntity.StateByte15F..167`; `:69`
  (`+0x15E = 0`) and `:75` (`+0x162 = 0`) write zero into a fresh block and have no field. The `:70`
  clip select is the call the class-5 arm already made with index 0 (`gInitRailMoverEntity.c:107-114`),
  so it is the same state. No ported reader consumes the bytes yet: this is data coverage of the tail,
  not executed behaviour, measured on the six shipped `M2C.MIS` type-26 records
  (`...ShippedCactType26Records_CopyTheDescriptorBytesOfTheSetupTail`).
- **Type-28 slot count — implemented (data coverage).** `gInitType28Entity.c:60,76`: the mounted-part
  loop walks four slots and leaves `arg1[0x73] = 4`; field `CactClassFiveEntity.ChildSlotCount`.
  Regression `...ShippedCactType28Records_LeaveTheFourSlotCount`.
- **Mutation proofs (task/1218-253).** `CactClassFiveResidualTests` is 3/3 green. Zeroing the six
  descriptor copies in `CactClassFiveEntity.Create` turns 1/3 red (the type-26 case, e.g. `+0x163`
  expected 33, read 0); dropping `entity.ChildSlotCount = 4` turns 1/3 red (expected 4, read 0); not
  accumulating the draw counter turns 1/3 red (expected 117 faces, read 0). Each file was restored
  byte-identically (`sha256 12c86f016f55b1330aea14703a8eace92e659a224c7193d5616cc15078840359` for
  `CactClassFiveEntity.cs`, `sha256 00f50cfeac9297d5a598af28fb02af9ec5b7e50f594591015ebf440972a12a1c`
  for `LevelScene.cs`
  before and after), rebuilt and green again. Full suites after the delivery: Assets 5203 passed / 0
  failed / 0 skipped, Gpu 144 / 0 / 0.
- **Rail mover, Csac path and types 20/26 — implemented.** `CsacUnitSpawner.TrySpawn` now registers
  the unit for every dispatch type whose message-2 arm reaches `gInitRailMoverEntity`
  (`gHandleType5Entity` `L80038318`): 5, 20 (`gSetupMountedTurretCarrier.c:73`), 26
  (`gSetupType26Entity.c:68`) and 28 (`gInitType28Entity.c:53`), gated on `unit.Flags & 0x4000`
  alone. The old extra predicate `pathNetwork is not null` had no C counterpart: the flag test at
  `gInitRailMoverEntity.c:124-126` runs after `gInitRailSegment` (`:104`) but does not depend on it.
  Regression `RailMoverGroundRegistrationTests` (synthetic, through the real spawner and
  `EntityWorld.CullActive`; removing the registration call turns all four cases red).
- **Rail mover, negative shipped census — recorded.**
  `RailMoverGroundRegistrationTests.NoShippedClassFiveRecordCarriesFlag4000` walks every Cact and
  Csac record of all 14 shipped CW and PA missions: types 5/20/26/28 are present in both containers,
  and not one record carries `0x4000`.
- **Type-12 draw — implemented.** A placed prop is an entity of D_800A8F90, so `LevelScene.Render`
  now admits it through the per-view entity gather (`gBuildSingleViewObjectGrid.c:128-190`, view-0
  half of `gBuildDualViewObjectListsAndGrid.c:129-193`): the point of its disc
  (`PlacedProp.ViewDisc`, `obj+0x5C/+0x64` centre, `obj+0x68` radius) nearest `D_800A3190[0]` is
  clamped into the 5x5 block and its own sub-cell bit must be set; message 3 then submits the model
  unless `obj+0x24` carries `0x20` (`80062EB8.c:66-74` -> `8002AD58.c:83-87`). `PlacedProp` no
  longer rides `ObjectRegistry.SceneRenderProps` (the type-0x60 path of `gDrawCellWindowModels`),
  and `LevelScene` exposes `VisiblePlacedProps`, `DrawnPlacedProps`, `PlacedPropPrimitives` and
  `PlacedPropPasses`. On M2C the stand-in drew props whose own sub-cell the view cone does not cover
  (53 of the 429 placements scanned), which is the divergence the two `PlacedPropEntityDrawTests`
  pin on shipped records.
- **Type-12 base damage arms — negative on shipped data.** `gEntityBaseHandler` routes messages 11
  and 14 to `gApplyEntityBaseDamage` (`8002AD58.c:98-100`), whose first test is
  `if (object->flags & 0x80) return 0;` (`8002AA1C.c:87-89`) - before any write. Every shipped
  type-12 record carries bit `0x80` (22 records: M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1; pinned
  by `PlacedPropEntityDrawTests.ShippedType12Records_CarryTheIgnoreHitsBit`), so `PlacedProp`'s
  answer of 0 for those messages is exactly the C's result and no shipped prop can be damaged in
  retail either.
- **Cact class-5 records (types 5/26/28) — loaded through the production walk (todo 253 open item 1,
  bounded slice).** `src/FutureCop.Game/CactClassFiveEntity.cs` ports the message-2 arm
  `gHandleType5Entity` -> `gInitRailMoverEntity` (`800382B4.c` `L80038318`,
  `gInitRailMoverEntity.c:96-127`) for the three dispatch types that share it: `gInitEntityBase`
  field copy, the `+0xA0` attack slot (`:102`), the rail segment (`:104`), `gOrientEntityBasis`
  (`:105`, all three branches of `80037EB4.c:74-104`), the cleared sub-state (`:106`), the type-5
  clip bytes and track start (`:107-114`), the frame vertex (`:116-122`) and the
  `flags & 0x4000` ground registration (`:123-126`), plus the type-28 `+0xA0` clear of
  `gInitType28Entity.c:88`. `LevelScene`'s archive walk dispatches the records; a shipped type-5/26/28
  record therefore reaches the rail-mover registration instead of being dropped. Measured: all 195
  shipped Cact class-5 records of the nine CW missions load with an initialized rail segment (LAX1
  15, LAX2 15, M1A1 3, M2C 27, M3A 23, M3B 82, M4A1 12, OV 11, UN 7; PA missions carry none), and
  the frame tick steps them (`ShippedCactClassFiveRecord_StepsAlongItsRailOnTheFrameTick`).
  Regression: `RailMoverGroundRegistrationTests.ShippedCactClassFiveRecords_LoadThroughTheArchiveWalkAndReachTheRailMoverSetup`
  (M2C, 27 records) plus a synthetic `0x4000` case on the shipped M2C record 219
  (`SyntheticCactClassFiveRecordWithFlag4000_RegistersAndRemovesTheGroundObject`). Mutations measured
  red on the new code (`RailMoverGroundRegistrationTests`, 8 tests): dropping `Type5EntityType` from
  `EntityTypes` 3/8 red, removing the registration block 1/8 red, removing the `gOrientEntityBasis`
  call 1/8 red (and 5/14 red across that suite plus `CactArchiveOrderTests`); each restored
  byte-identically (`sha256 52516ab6…` before and after) and green again after a rebuild.
- **Archive-order ids moved by the new loader — re-derived.** `CactArchiveOrderTests.AssertFamilyIds`
  now advances the id counter for every class-5 record (one id each, `8004D444.c:57-59`), and the
  pinned ids moved by the number of class-5 records ahead of them in the archive: M2C type-11 115
  8 -> 26 (18 ahead), M3B prop 27 33 -> 110 (77 ahead), OV type-11 155 8 -> 9 and prop 235 16 -> 17
  (1 ahead), M1A1 kind-33 family 128 52/53/54 -> 55/56/57 (3 ahead).

## Implementation

- `src/FutureCop.Game/CsacUnitSpawner.cs`: the rail-mover arm covers types 5/20/26/28 on the
  `0x4000` flag word (`gInitRailMoverEntity.c:124-126`); `SpawnedCsacUnit.Type26EntityType` names the
  dispatch type of `gSetupType26Entity`.
- `src/FutureCop.Game/MapObjectRegistry.cs`: `PlacedProp.ViewDisc` (obj+0x68 = `frameBounds[0][6]
  << 4`, distinct from the `+0x6E` width the ground query reads), `PlacedProp` out of
  `SceneRenderProps`, and the damage-arm comment replaced by the census above.
- `src/FutureCop.View/LevelScene.cs`: the placed-prop entity pass (gather plus message-3 gate) and
  its counters/pass list; `src/FutureCop.View/SceneNodeState.cs`: `PlacedPropPass`.
- `src/FutureCop.Game/CactClassFiveEntity.cs` (new): `CactClassFiveEntity` + `CactClassFiveLoader`
  for `Cact` dispatch types 5/26/28 - the message-2 arm of `gHandleType5Entity`
  (`gInitRailMoverEntity`), the message dispatch of `800382B4.c:129-332` for the arms whose
  sub-calls are ported (1, 2, 3, 4/5 guards, 6 frame tick, 13 flag-gated `gRemoveGroundKeyEntry`,
  14, 15) and the frame body of `:255-301`.
- `src/FutureCop.View/LevelScene.cs`: the class-5 arm of the Cact archive walk, reading the
  `Cnet` table the record's `aRSL` list names from `CsacUnitSpawner.PathNetworks`.
- `src/FutureCop.Game/CactClassFiveEntity.cs`: `StateByte15F`..`StateByte167` (the type-26 descriptor
  copy of `gSetupType26Entity.c:73-83`) and `ChildSlotCount` (the type-28 slot counter of
  `gInitType28Entity.c:76`).
- `src/FutureCop.View/LevelScene.cs`: `CactClassFivePrimitives` and the class-5 arm of the render pass
  (message 3 of `gEntityBaseHandler.c:83-87`).
- Tests: `tests/FutureCop.Assets.Tests/CactClassFiveResidualTests.cs` (new: the two tails and the draw),
  `tests/FutureCop.Assets.Tests/PlacedPropEntityDrawTests.cs` (new),
  `tests/FutureCop.Assets.Tests/RailMoverGroundRegistrationTests.cs` (new), and the changed
  expectations of
  `PlacedPropGroundObjectTests.ShippedM2CPlacedProps_ReachTheScenePropRenderPathAndCullOutsideTheCellWindow`
  (renamed to `..._ReachTheRegionEntityPassAndCullOutsideItsWindow`; it used to assert membership in
  `SceneRenderProps` and to read `VisibleSceneProps`, both of which belonged to the stand-in; the
  pixel assertion is unchanged).

## Open

Still outside this delivery:

What this round delivered is in `## Status`. What stays open, each with the evidence that it needs
more than this slice:

- **Type-26 lock range and mode clamp (`gSetupType26Entity.c:80-102`) — not portable on the current
  evidence.** The three remaining statements read block words no writer initialises: `+0x158 =
  +0x10C` (`:80-82`), the lock range `+0x15A = aa - rng % (aa >> 1)` with `aa = +0xAA` (`:85-89`) and
  the `+0x10C`/`+0x10E` clamp of the mode arm (`:96-102`). The block comes from `gAllocMemory`
  (`func_80017EBC`, `gSpawnQueuedEntity.c:54`), which does not clear memory - every caller memsets its
  block itself (`gInitMapTables.c:64-67`) - and neither `gInitEntityBase` (`8002A5F4.c:102-167`) nor
  `gInitRailMoverEntity` (`gInitRailMoverEntity.c:101-123`) writes `+0xAA`, `+0x10C` or `+0x10E`.
  A zero `aa` also makes `r % d` divide by zero. The only readers are the unported type-26 actor
  machine (`gUpdateType26Actor.c:190-287`, `gConsiderType26Target.c:50-53`). A type-26 entity keeps the
  class-5 clip fields and the `+0x15A` the class-5 arm wrote at `:106`; its tick
  (`gHandleType26Entity`, `gUpdateType26Actor`) is not ported either.
- **Type-28 mounted parts (`gInitType28Entity.c:56-75`) — reachable, blocked on the child host.** The
  presence word of slot i is `*(u32 *)(list + 0x20 + 8i)`, i.e. the `name` word (resolved resource
  pointer) of LSRa entries 3..6 (`gLoadActorChunk.c:146-156`; `Unk4D6D4List` has the count at +0 and
  8-byte `{group, name}` entries, so +0x20/+0x28/+0x30/+0x38 are those four name words). This is not
  latent: all six shipped Cact type-28 records carry 7 `aRSL` entries and up to three present slots
  (LAX1 102, LAX2 102/134/82/255, M2C 27 - M2C 27 lists Cobj 32/33/34 and a null fourth). Closing it
  needs `gSpawnMountedPartChild` (`80039418.c`) with its kind-0x15 child handler
  (`gHandleMountedPartMsg`, `80039298.c`) driven by a class-5 parent. The port's kind-0x15 child
  (`MountedTurret`) is built on the type-20 `MountedTurretCarrier` host in `MountedTurretCarrier.cs`,
  which this todo does not own, so the child stays unspawned rather than half-wired. Also missing: the
  `+0x158..+0x164` child words and the child tick (`80038A00.c`). The parent's `+0x73` counter and
  `+0xA0` clear are delivered.
- **`+0xA0` slot of a type-26 record.** `gInitRailMoverEntity.c:102` installs it for every class-5
  type, but `ArmyTypeHandler.Create` maps only 5/28 (`EntityTypeDispatch.ResolveHandler` returns
  `EntityHandlerKind.Type26` for 26 and that file is outside this change); a type-26 entity therefore
  has no attack slot. The same gap already applies to a type-26 `Csac` unit.
- **Message 7 activation (`800382B4.c:197-247`).** `gSpawnEntitySlotTypes` (`func_8003B898`, the
  cell-part spawn) is not ported, so the arm falls through to the base handler. `gSelectAnimationClip`
  itself is `MechAnimation.Play`. The `unk158 == 0xFF` guard of `:187` holds for most shipped type-5
  records, so the arm is only reachable for a record whose `tACT +0x4A` is not `0xFF` (M2C 325/111
  `0xFF`, OV 208/350/476/531 `0x44`/`0x41`).
- **Message 8 `gUpdateChaseApproachSpeed` (`func_80037B28`, `:249-250`).**
- **Message 5 `gResolveRailMoverContact` (`func_800379D4`, `:141-145`).** Unported; message 4/5 keep
  the base answer, message 6 runs the frame body.
- **The shared tail `gStepIdleActorTurn` (`func_800381D4`, `:186-195`) is dormant for class 5.** Its
  gate is `(+0x118 & 0x2000) != 0 && +0x1C < 0 && +0x102 > 0`, and `+0x102` is written only by the
  type-9 flyer (`gInitHoverEnemy.c:151`, `gUpdateHoverEnemy.c:74` reload); no class-5 arm writes it, so
  the call is unreachable for these records on any deterministic block state.
- **Message 13 hit-point table (`:317-329`).** The record table `unkDC`/`unk120` of the piece-count
  decrement is not modelled; only the flag-gated `gRemoveGroundKeyEntry` half runs. No shipped record
  carries `0x4000`, so both halves are latent.
- **Message 9/10 delivery, the `+0x84` scale and the message-12 arm.** The class-5 motion body runs on
  the port's message-6 frame tick (like `SpawnedCsacUnit.StepRetailMover`); retail's message 9 stays the
  `AreaHit` damage path and message 10 the pair gate. The animation scale of `:258-264`
  (`(+0xCC)->+0x01`, `+0x84 * dt`) is not modelled, and message 12
  (`gSubmitModelWithUvOffset(self, +0x159)`, `:310-315`) keeps the base answer: the draw itself is the
  message-3 pass delivered this round.
- **Cact type-20 ground registration — settled, blocked on the carrier's class-5 setup.** The 64
  shipped Cact type-20 records are placed by `PlaceMissionObjects` -> `CreateMissionObject` ->
  `MountedTurretCarrier`, and production never sets `ConfigureCarrier`, so `Class5Handler` is null and
  `OnMessage(2)` runs no part of `gHandleType5Entity(2)` -> `gInitRailMoverEntity`: no model instance at
  `+0x28` (`:101`), no rail segment writing `+0x50` (`:104`), no `gOrientEntityBasis` writing `+0x2C`
  (`:105`). The carrier's `Basis` therefore stays the identity and its `Position` stays the record
  position. A `0x4000` entry registered from that state would carry no model and no matrix, so
  `func_8006320C` could never hit it - registering it would invent a pose. Closing it means porting the
  class-5 message-2 chain onto the carrier (bound model, live pose, `IGroundSurface`) inside
  `MountedTurretCarrier.cs`/`MapObjectRegistry.cs`, which is outside this todo's changed files. No
  shipped record of the type carries `0x4000`
  (`RailMoverGroundRegistrationTests.NoShippedClassFiveRecordCarriesFlag4000`).
- **Base damage arms for a record without `0x80` — settled, unreachable in this port.** A placed prop
  of such a record would need messages 11/14 routed to `gApplyEntityBaseDamage`, with the attacker
  payload retail passes (the pair pass of `800620D8.c:99-100` hands the colliding entity block as
  `data`), and membership of D_800A8F90 (`EntityWorld`): `IRegisteredMapObject.OnMessage(int,int,int)`
  carries no payload, and the port keeps registered map objects outside the active list, so no ported
  damage source reaches them. No shipped type-12 record is in that situation (22 records, all with
  `0x80`, pinned in `PlacedPropEntityDrawTests`).
