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
`task/1217-253` (base `0e53a8b`) as the bounded slice below. Still open: the type-26/type-28 tails
and the class-5 arms beyond the frame tick, the type-20 ground registration (item 2) and the base
damage arms of a record that does not carry the ignore-hits bit - all scoped under `## Open`.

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
- Tests: `tests/FutureCop.Assets.Tests/PlacedPropEntityDrawTests.cs` (new),
  `tests/FutureCop.Assets.Tests/RailMoverGroundRegistrationTests.cs` (new), and the changed
  expectations of
  `PlacedPropGroundObjectTests.ShippedM2CPlacedProps_ReachTheScenePropRenderPathAndCullOutsideTheCellWindow`
  (renamed to `..._ReachTheRegionEntityPassAndCullOutsideItsWindow`; it used to assert membership in
  `SceneRenderProps` and to read `VisibleSceneProps`, both of which belonged to the stand-in; the
  pixel assertion is unchanged).

## Open

Still outside this delivery:

- **Cact class-5: the type-26 and type-28 tails, and the class-5 arms beyond the frame tick.**
  Delivered is the shared message-2 setup and the frame body (see `## Status`). Still open, each with
  the reason it needs more than this slice:
  - **Type-26 setup (`gSetupType26Entity.c:70-100`).** `+0x15E = 0`, clip 0 on the `+0xC8` track
    (`:69`), the `+0x48..+0x4F` descriptor copies into `+0x15F..+0x167` (`:71-83`), `+0x158 =
    +0x10C`, the randomized lock range `+0x15A = aa - rng % (aa >> 1)` (`:85-89`) and the
    `+0x10C`/`+0x10E` clamp of the mode switch (`:91-100`) need the class-26 range words `+0xAA`,
    `+0x10C` and `+0x10E`, which no ported class owns; a type-26 entity keeps the class-5 clip
    fields instead. Its tick `gHandleType26Entity`/`gUpdateType26Actor` is not ported either.
  - **Type-28 mounted parts (`gInitType28Entity.c:56-84`).** The four children come from
    `gSpawnMountedPartChild` (`func_80039418`), which is ported only as the type-20
    `MountedTurret` shell with a host-driven pose; a type-28 parent has no `obj +0x73` slot count,
    no `+0x158..+0x164` child words and no child tick (`80038A00.c`). The parent's `+0xA0` clear
    (`:88`) is delivered, so the parent does not fire.
  - **`+0xA0` slot of a type-26 record.** `gInitRailMoverEntity.c:102` installs it for every
    class-5 type, but `ArmyTypeHandler.Create` maps only 5/28 (`EntityTypeDispatch.ResolveHandler`
    returns `EntityHandlerKind.Type26` for 26 and that file is outside this change); a type-26 entity
    therefore has no attack slot. The same gap already applies to a type-26 `Csac` unit.
  - **Message 7 activation (`800382B4.c:197-247`).** `gSelectAnimationClip` (`func_800448D8`) and
    `gSpawnEntitySlotTypes` (`func_8003B898`, the cell-part spawn) are not ported; the arm falls
    through to the base handler like every other unported arm. The `unk158 == 0xFF` guard of `:187`
    holds for most shipped type-5 records, so the arm is only reachable for a record whose `tACT
    +0x4A` is not `0xFF` (M2C 325/111 `0xFF`, OV 208/350/476/531 `0x44`/`0x41`).
  - **Message 8 `gUpdateChaseApproachSpeed` (`func_80037B28`, `:249-250`).**
  - **Message 5 `gResolveRailMoverContact` (`func_800379D4`, `:141-145`) and the shared tail
    `gStepIdleActorTurn` (`func_800381D4`, `:186-195`)**, both unported; message 4/5 keep the base
    answer, message 6 runs the frame body.
  - **Message 13 hit-point table (`:317-329`).** The record table `unkDC`/`unk120` of the
    piece-count decrement is not modelled; only the flag-gated `gRemoveGroundKeyEntry` half runs.
    No shipped record carries `0x4000`, so both halves are latent.
  - **Message 9/10 delivery and the draw.** The class-5 motion body runs on the port's message-6
    frame tick (like `SpawnedCsacUnit.StepRetailMover`); retail's message 9 stays the `AreaHit`
    damage path and message 10 the pair gate. The animation scale of `:258-264` (`(+0xCC)->+0x01`,
    `+0x84 * dt`) is not modelled, and the draw (message 3 `gEntityBaseHandler` / message 12
    `gSubmitModelWithUvOffset(self, +0x159)`) has no `LevelScene` pass yet, so a class-5 entity is
    not rendered.
- **Cact type-20 cannot register yet.** The class has a loader (`MountedTurretCarrier`) but no bound
  model instance, no `obj+0x2C` matrix (the class-5 host handler owns it) and no
  `IGroundSurface`/`GroundObjectPose`, so a ground entry would carry no box and never hit. Wiring
  that means porting `gOrientEntityBasis`/`gInitEntityBase` for the carrier first. No shipped
  mission places type 20 as a Cact record with `0x4000`.
- **Base damage arms for a record without `0x80`.** A placed prop of such a record would need
  messages 11/14 routed to `gApplyEntityBaseDamage` and, like every other damaged entity, membership
  of D_800A8F90 (`EntityWorld`): the port keeps registered map objects outside the active list, so
  no ported damage source reaches them. No shipped type-12 record is in that situation.
