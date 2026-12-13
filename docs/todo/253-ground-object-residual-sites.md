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
